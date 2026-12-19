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
    using Core.Utilities;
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
#if PAL3A
        ICommandExecutor<ScenePostLoadingNotification>,
#endif
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ResetGameStateCommand>,
        ICommandExecutor<SettingChangedNotification>
    {
        private readonly Camera _camera;
        private readonly GameObject _rain;
        private readonly RainRenderer _rainRenderer;
        private readonly SceneManager _sceneManager;
#if PAL3
        private readonly SnowRenderer _snowRenderer;
        private readonly SnowRenderer _originalParticleSnow;
        private readonly UnderwaterEffect _underwaterEffect;
        private readonly UnderwaterEffect _originalUnderwaterEffect;
#endif

        private bool _rainEnabled;
        private bool _rainSuspendedByState;

        internal bool IsRainActive => _rainEnabled;

        internal bool IsRainPresentationSuspended => IsRainSuspended();

        private readonly UniversalAdditionalCameraData _cameraData;
        private readonly GameSettings _settings;
        private readonly VolumeFrameworkUpdateMode _originalVolumeUpdateMode;
        private readonly VolumeStack _originalVolumeStack;
        private readonly bool _originalPostProcessing;
        private readonly bool _originalHdr;
        private readonly Pal3ScreenEffects _screenEffects;
        private readonly bool _originalScreenEffectsEnabled;
        private readonly bool _originalDistortion;
        private readonly bool _originalSnow;
        private readonly Bloom _bloom;
        private readonly ColorAdjustments _colorGrading;
        private readonly Vignette _vignette;
        private VolumeStack _volumeStack;
        private bool _volumeDirty = true;
        private bool _gradingEnabled;
        private int _currentAppliedEffectMode = -1;
        private bool _disposed;

        public PostProcessManager(VolumeProfile profile, Camera camera, GameSettings settings,
            Func<Texture2D> snowTextureSource = null)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (camera == null)
                throw new ArgumentNullException(nameof(camera));
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));
            camera.TryGetComponent(out Pal3ScreenEffects existingEffects);
#if PAL3
            if (snowTextureSource == null)
                throw new ArgumentNullException(nameof(snowTextureSource));
            // An ordinary off command retains its pool, so an attached owner
            // remains exclusive even while its Snow flag is false.
            if (existingEffects != null && existingEffects.ParticleSnow != null)
                throw new InvalidOperationException("This camera already has a snow presentation owner.");
            if (existingEffects != null && existingEffects.NativeUnderwater != null)
                throw new InvalidOperationException("This camera already has an underwater presentation owner.");
#endif
            _camera = camera;
            _settings = settings;
            _cameraData = camera.GetUniversalAdditionalCameraData();
            _originalVolumeUpdateMode = camera.GetVolumeFrameworkUpdateMode();
            _originalVolumeStack = _cameraData.volumeStack;
            _originalPostProcessing = _cameraData.renderPostProcessing;
            _originalHdr = camera.allowHDR;
            _screenEffects = existingEffects != null ? existingEffects : camera.gameObject.AddComponent<Pal3ScreenEffects>();
            _originalScreenEffectsEnabled = existingEffects != null && existingEffects.enabled;
            _originalDistortion = _screenEffects.Distortion;
            _originalSnow = _screenEffects.Snow;
#if PAL3
            _originalParticleSnow = _screenEffects.ParticleSnow;
            _originalUnderwaterEffect = _screenEffects.NativeUnderwater;
            GameObject snowRoot = null;
#endif
            try
            {
#if PAL3
                // Create both owners before publishing either camera binding.
                // Any later failure uses the same identity-aware cleanup.
                _underwaterEffect = new UnderwaterEffect(camera, _screenEffects);
                snowRoot = new GameObject("Native snow");
                snowRoot.transform.SetParent(camera.transform, false);
                _snowRenderer = snowRoot.AddComponent<SnowRenderer>();
                _snowRenderer.Initialize(camera, _screenEffects, snowTextureSource);
#endif
#if PAL3A
                _screenEffects.enabled = true;
#endif
                GameStateManager states = ServiceLocator.GetExisting<GameStateManager>();
                _rainSuspendedByState = states != null &&
                    states.GetCurrentState() is GameState.Combat or GameState.VideoPlaying;
                _sceneManager = ServiceLocator.GetExisting<SceneManager>();

                _rain = new GameObject("Native rain");
                _rain.transform.SetParent(camera.transform, false);
                _rainRenderer = _rain.AddComponent<RainRenderer>();
                _rainRenderer.SuspendRequested = IsRainSuspended;
                _rain.SetActive(false);
                if (_sceneManager != null)
                {
                    _sceneManager.OverworldBattleSuspensionChanged += OnOverworldBattleSuspensionChanged;
                }
                profile.TryGet(out _bloom);
                profile.TryGet(out _colorGrading);
                profile.TryGet(out _vignette);

#if PAL3
                _screenEffects.ParticleSnow = _snowRenderer;
                _screenEffects.NativeUnderwater = _underwaterEffect;
                _screenEffects.enabled = true;
#endif
                UpdateBloom();
                RenderPipelineManager.beginCameraRendering += RefreshVolumeStack;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }
            catch
            {
                Dispose();
#if PAL3
                // AddComponent can fail before the readonly renderer is set.
                if (_snowRenderer == null && snowRoot != null)
                    UnityEngine.Object.Destroy(snowRoot);
#endif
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

        internal bool RequiresPostProcessing => BloomEnabled || _gradingEnabled;

        private bool BloomEnabled => _bloom != null && _settings.EnhancedGraphicsActive && _settings.BloomEnabled;

        private void UpdateBloom()
        {
            _camera.allowHDR = BloomEnabled;
            _volumeDirty = true;
            UpdateCameraPostProcessing();
        }

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName == nameof(GameSettings.BloomEnabled)) UpdateBloom();
        }

        private void UpdateCameraPostProcessing()
        {
            _cameraData.renderPostProcessing = RequiresPostProcessing;
        }

        private void RefreshVolumeStack(ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera || (!_volumeDirty && _volumeStack?.isValid == true)) return;

            // Rebuild from URP defaults only when settings change. A private stack avoids
            // blending another camera's Volume even when both cameras share a profile.
            var manager = VolumeManager.instance;
            var previous = _volumeStack;
            _volumeStack = manager.CreateStack();
            _cameraData.volumeStack = _volumeStack;
            camera.SetVolumeFrameworkUpdateMode(VolumeFrameworkUpdateMode.ViaScripting);
            manager.Update(_volumeStack, null, 0);

            if (BloomEnabled) _bloom.Override(_volumeStack.GetComponent<Bloom>(), 1f);
            if (_gradingEnabled)
            {
                _colorGrading?.Override(_volumeStack.GetComponent<ColorAdjustments>(), 1f);
                _vignette?.Override(_volumeStack.GetComponent<Vignette>(), 1f);
            }

            DestroyVolumeStack(previous);
            _volumeDirty = false;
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
#if PAL3
            // Each binding has independent ownership. Owning snow cannot
            // authorize restoring flags over a replacement underwater owner.
            if (_screenEffects != null)
            {
                bool ownsSnow = _snowRenderer != null && ReferenceEquals(_screenEffects.ParticleSnow, _snowRenderer);
                bool ownsUnderwater = _underwaterEffect != null &&
                    ReferenceEquals(_screenEffects.NativeUnderwater, _underwaterEffect);
                if (ownsSnow)
                {
                    _screenEffects.ParticleSnow = _originalParticleSnow;
                    _screenEffects.Snow = _originalSnow;
                }
                if (ownsUnderwater)
                {
                    _screenEffects.NativeUnderwater = _originalUnderwaterEffect;
                    _screenEffects.Distortion = _originalDistortion;
                }
                if (ownsSnow && ownsUnderwater)
                    _screenEffects.enabled = _originalScreenEffectsEnabled;
            }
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
#if PAL3A
            if (_screenEffects != null)
            {
                _screenEffects.Distortion = _originalDistortion;
                _screenEffects.Snow = _originalSnow;
                _screenEffects.enabled = _originalScreenEffectsEnabled;
            }
#endif
#if PAL3
            // Remove output ownership before deferred Unity destruction.
            if (_snowRenderer != null)
                UnityEngine.Object.Destroy(_snowRenderer.gameObject);
#endif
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
#if PAL3
            _snowRenderer.Clear();
#endif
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

            _rainSuspendedByState = command.NewState is GameState.Combat or GameState.VideoPlaying;
            if (_rainEnabled)
            {
                _rainRenderer.SyncVisibility();
            }
        }

        private bool IsRainSuspended() =>
            _rainSuspendedByState || _sceneManager is { IsOverworldSuspendedForBattle: true };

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
            _screenEffects.Snow = command.Active != 0;
        }

#if PAL3A
        public void Execute(ScenePostLoadingNotification command)
        {
            if (command.NewSceneInfo.Is("q02", "hs") ||
                command.NewSceneInfo.Is("q02", "qs") ||
                command.NewSceneInfo.Is("q02", "xs") ||
                command.NewSceneInfo.Is("q02", "zs"))
            {
                _screenEffects.Snow = true;
            }
        }
#endif

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
            _screenEffects.Snow = false;
        }
    }
}