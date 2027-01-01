// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Effect.PostProcessing
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Engine.Services;
    using Rendering.ScreenEffects;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;

    public sealed class PostProcessManager : IDisposable,
        ICommandExecutor<EffectSetScreenEffectCommand>,
        ICommandExecutor<EffectShowSnowCommand>,
        ICommandExecutor<SceneEnableRainCommand>,
        ICommandExecutor<GameStateChangedNotification>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly Camera _camera;
        private readonly GameObject _rain;
        private readonly RainRenderer _rainRenderer;
        private readonly SceneManager _sceneManager;
        private readonly SnowRenderer _snowRenderer;
        private readonly SnowRenderer _originalParticleSnow;
#if PAL3
        private readonly UnderwaterEffect _underwaterEffect;
        private readonly UnderwaterEffect _originalUnderwaterEffect;
#endif

        private bool _rainEnabled;
        private bool _weatherSuspendedByState;

        internal bool IsRainActive => _rainEnabled;

        internal bool IsRainPresentationSuspended => IsWeatherSuspended();

        private readonly UniversalAdditionalCameraData _cameraData;
        private readonly VolumeFrameworkUpdateMode _originalVolumeUpdateMode;
        private readonly VolumeStack _originalVolumeStack;
        private readonly bool _originalPostProcessing;
        private readonly bool _originalHdr;
        private readonly Pal3ScreenEffects _screenEffects;
        private readonly Func<(DepthOfFieldQuality Mode, Vector3 Focus)> _depthOfField;
        private readonly Func<(DepthOfFieldQuality Mode, Vector3 Focus)> _originalDepthOfField;
        private readonly bool _originalScreenEffectsEnabled;
        private readonly bool _originalDistortion;
        private readonly bool _originalSnow;
        private readonly ColorAdjustments _colorGrading;
        private readonly Vignette _vignette;
        private VolumeStack _volumeStack;
        private VolumeStack _snapshotGrading;
        private bool _volumeDirty = true;
        private bool _gradingEnabled;
        private int _currentAppliedEffectMode = -1;
        private bool _disposed;

        public PostProcessManager(VolumeProfile profile, Camera camera,
            Func<(DepthOfFieldQuality Mode, Vector3 Focus)> depthOfField = null)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (camera == null)
                throw new ArgumentNullException(nameof(camera));
            camera.TryGetComponent(out Pal3ScreenEffects existingEffects);
            if (existingEffects != null && existingEffects.ParticleSnow != null)
                throw new InvalidOperationException("This camera already has a snow presentation owner.");
#if PAL3
            if (existingEffects != null && existingEffects.NativeUnderwater != null)
                throw new InvalidOperationException("This camera already has an underwater presentation owner.");
#endif
            _camera = camera;
            _cameraData = camera.GetUniversalAdditionalCameraData();
            _originalVolumeUpdateMode = camera.GetVolumeFrameworkUpdateMode();
            _originalVolumeStack = _cameraData.volumeStack;
            _originalPostProcessing = _cameraData.renderPostProcessing;
            _originalHdr = camera.allowHDR;
            _screenEffects = existingEffects != null ? existingEffects : camera.gameObject.AddComponent<Pal3ScreenEffects>();
            _originalScreenEffectsEnabled = existingEffects != null && existingEffects.enabled;
            _depthOfField = depthOfField;
            _originalDepthOfField = _screenEffects.DepthOfField;
            _originalDistortion = _screenEffects.Distortion;
            _originalSnow = _screenEffects.Snow;
            _originalParticleSnow = _screenEffects.ParticleSnow;
#if PAL3
            _originalUnderwaterEffect = _screenEffects.NativeUnderwater;
#endif
            GameObject snowRoot = null;
            try
            {
#if PAL3
                _underwaterEffect = new UnderwaterEffect(camera, _screenEffects);
#endif
                snowRoot = new GameObject("Native snow");
                snowRoot.transform.SetParent(camera.transform, false);
                _snowRenderer = snowRoot.AddComponent<SnowRenderer>();
                _snowRenderer.Initialize(camera, _screenEffects, IsWeatherSuspended);
                GameStateManager states = ServiceLocator.GetExisting<GameStateManager>();
                _weatherSuspendedByState = states != null &&
                    states.GetCurrentState() is GameState.Combat or GameState.VideoPlaying;
                _sceneManager = ServiceLocator.GetExisting<SceneManager>();

                _rain = new GameObject("Native rain");
                _rain.transform.SetParent(camera.transform, false);
                _rainRenderer = _rain.AddComponent<RainRenderer>();
                _rainRenderer.SuspendRequested = IsWeatherSuspended;
                _rain.SetActive(false);
                if (_sceneManager != null)
                {
                    _sceneManager.OverworldBattleSuspensionChanged += OnOverworldBattleSuspensionChanged;
                }
                profile.TryGet(out _colorGrading);
                profile.TryGet(out _vignette);

                _screenEffects.DepthOfField = depthOfField;
                _screenEffects.ParticleSnow = _snowRenderer;
                _screenEffects.Snow = false;
#if PAL3
                _screenEffects.NativeUnderwater = _underwaterEffect;
#endif
                _screenEffects.enabled = true;
                _camera.allowHDR = false;
                UpdateCameraPostProcessing();
                RenderPipelineManager.beginCameraRendering += RefreshVolumeStack;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }
            catch
            {
                Dispose();
                // AddComponent can fail before the readonly renderer is set.
                if (_snowRenderer == null && snowRoot != null)
                    UnityEngine.Object.Destroy(snowRoot);
                if (existingEffects == null && _screenEffects != null)
                {
                    _screenEffects.enabled = false;
                    UnityEngine.Object.Destroy(_screenEffects);
                }
                throw;
            }
        }

#if PAL3
        internal void Update(float deltaTime)
        {
            if (!_disposed && _underwaterEffect.IsActiveFor(_camera))
                _underwaterEffect.Advance(deltaTime);
        }
#endif

        internal void SetStoryEffects(Color curtain, bool visible)
        {
            _screenEffects.Curtain = curtain;
            _screenEffects.StoryBlur = Mathf.MoveTowards(_screenEffects.StoryBlur, visible ? 1f : 0f, Time.unscaledDeltaTime / .24f);
        }

        internal bool RequiresPostProcessing => _gradingEnabled;

        private void UpdateCameraPostProcessing()
        {
            _cameraData.renderPostProcessing = RequiresPostProcessing;
        }

        private void RefreshVolumeStack(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera)
            {
                if (_gradingEnabled && Rendering.WorldSnapshotRenderer.SceneCamera(camera) == _camera)
                {
                    // SingleCameraRequest skips URP's normal volume update. A save
                    // can precede the first world render after a grading command.
                    if (_snapshotGrading?.isValid != true)
                        _snapshotGrading = CreateVolumeStack();
                    VolumeManager.instance.stack = _snapshotGrading;
                    camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                }
                return;
            }
            if (!_volumeDirty && _volumeStack?.isValid == true)
                return;

            // Rebuild from URP defaults only when settings change. A private stack avoids
            // blending another camera's Volume even when both cameras share a profile.
            var previous = _volumeStack;
            _volumeStack = CreateVolumeStack();
            _cameraData.volumeStack = _volumeStack;
            camera.SetVolumeFrameworkUpdateMode(VolumeFrameworkUpdateMode.ViaScripting);
            DestroyVolumeStack(previous);
            _volumeDirty = false;
        }

        private VolumeStack CreateVolumeStack()
        {
            var manager = VolumeManager.instance;
            var stack = manager.CreateStack();
            manager.Update(stack, null, 0);
            if (_gradingEnabled)
            {
                _colorGrading?.Override(stack.GetComponent<ColorAdjustments>(), 1f);
                _vignette?.Override(stack.GetComponent<Vignette>(), 1f);
            }
            return stack;
        }

        private static void DestroyVolumeStack(VolumeStack stack)
        {
            if (stack?.isValid != true) return;
            var manager = VolumeManager.instance;
            if (manager.stack == stack) manager.ResetMainStack();
            manager.DestroyStack(stack);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // Each binding has independent ownership. Owning snow cannot
            // authorize restoring flags over a replacement underwater owner.
            if (_screenEffects != null)
            {
                bool ownsSnow = _snowRenderer is not null && ReferenceEquals(_screenEffects.ParticleSnow, _snowRenderer);
#if PAL3
                bool ownsUnderwater = _underwaterEffect != null &&
                    ReferenceEquals(_screenEffects.NativeUnderwater, _underwaterEffect);
#elif PAL3A
                const bool ownsUnderwater = true;
#endif
                bool ownsDepthOfField = ReferenceEquals(_screenEffects.DepthOfField, _depthOfField);
                if (ownsDepthOfField)
                {
                    _screenEffects.StoryBlur = 0;
                    _screenEffects.DepthOfField = _originalDepthOfField;
                }
                if (ownsSnow)
                {
                    _screenEffects.ParticleSnow = _originalParticleSnow;
                    _screenEffects.Snow = _originalSnow;
                }
                if (ownsUnderwater)
                {
#if PAL3
                    _screenEffects.NativeUnderwater = _originalUnderwaterEffect;
#endif
                    _screenEffects.Distortion = _originalDistortion;
                }
                if (ownsSnow && ownsUnderwater && ownsDepthOfField)
                    _screenEffects.enabled = _originalScreenEffectsEnabled;
            }
#if PAL3
            _underwaterEffect?.Dispose();
#endif
            if (_sceneManager != null)
            {
                _sceneManager.OverworldBattleSuspensionChanged -= OnOverworldBattleSuspensionChanged;
            }

            if (_rainRenderer != null)
            {
                _rainRenderer.SuspendRequested = null;
            }

            UnityEngine.Object.Destroy(_rain);
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            RenderPipelineManager.beginCameraRendering -= RefreshVolumeStack;
            // A never-active camera can be destroyed before this manager. Its
            // renderer then compares equal to null without having run OnDestroy.
            _snowRenderer?.ReleaseResources();
            if (_snowRenderer != null)
            {
                UnityEngine.Object.Destroy(_snowRenderer.gameObject);
            }
            DestroyVolumeStack(_snapshotGrading);
            DestroyVolumeStack(_volumeStack);
            if (_cameraData != null)
            {
                if (_volumeStack != null && _cameraData.volumeStack == _volumeStack)
                {
                    _cameraData.volumeStack = _originalVolumeStack?.isValid == true ? _originalVolumeStack : null;
                    _camera.SetVolumeFrameworkUpdateMode(_originalVolumeUpdateMode);
                }
                _cameraData.renderPostProcessing = _originalPostProcessing;
            }
            if (_camera != null) _camera.allowHDR = _originalHdr;
        }

        public int GetCurrentAppliedEffectMode()
        {
            return _currentAppliedEffectMode;
        }

        public void Execute(EffectSetScreenEffectCommand command)
        {
            switch (command.Mode)
            {
                // Disable all post-processing effects used by the game
                case -1:
                {
                    SetColorGrading(false);
                    _screenEffects.Distortion = false;
                    break;
                }
                // Distortion effect
                case 0:
                {
                    SetColorGrading(false);
                    _screenEffects.Distortion = true;
                    break;
                }
                // Vintage + color filter effect
                case 1:
                {
                    _screenEffects.Distortion = false;
                    SetColorGrading(true);
                    break;
                }
            }

            _currentAppliedEffectMode = command.Mode;
            UpdateCameraPostProcessing();
        }

        private void SetColorGrading(bool enabled)
        {
            if (_gradingEnabled == enabled) return;
            _gradingEnabled = enabled;
            _volumeDirty = true;
        }

        public void Execute(ResetGameStateCommand command)
        {
            Execute(new EffectSetScreenEffectCommand(-1));
            _screenEffects.Snow = false;
            _snowRenderer.Clear();
            _rainEnabled = false;
            _rain.SetActive(false);
        }

        public void Execute(SceneEnableRainCommand command)
        {
            bool enabled = command.Enable != 0;
            _rainEnabled = enabled;
            if (_rain.activeSelf != enabled)
            {
                _rain.SetActive(enabled);
            }

            if (enabled)
            {
                _rainRenderer.SyncVisibility();
            }
        }

        public void Execute(GameStateChangedNotification command)
        {
            GameStateManager states = ServiceLocator.GetExisting<GameStateManager>();
            if (states != null && (states.GetCurrentState() != command.NewState ||
                command.TransitionGeneration != 0 && command.TransitionGeneration != states.TransitionGeneration))
            {
                return;
            }

            _weatherSuspendedByState = command.NewState is GameState.Combat or GameState.VideoPlaying;
            if (_rainEnabled)
            {
                _rainRenderer.SyncVisibility();
            }
        }

        private bool IsWeatherSuspended() =>
            _weatherSuspendedByState || _sceneManager is { IsOverworldSuspendedForBattle: true };

        private void OnOverworldBattleSuspensionChanged(bool _)
        {
            if (!_disposed && _rainEnabled)
            {
                _rainRenderer.SyncVisibility();
            }
        }

        internal bool IsSnowActive => _screenEffects.Snow;

        public void Execute(EffectShowSnowCommand command)
        {
            // Keep decoding the original opcode. Outdoor snowfall belongs to the map.
        }

        public void Execute(ScenePostLoadingNotification command)
        {
            _screenEffects.Snow = _snowRenderer.Configure(command.NewSceneInfo);
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            _screenEffects.Snow = false;
            _snowRenderer.Clear();
        }
    }
}
