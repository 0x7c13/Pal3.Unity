// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Utilities;
    using Engine.Display;
    using Engine.Extensions;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;

    public sealed class RenderingSettingsManager : IDisposable,
        ICommandExecutor<SettingChangedNotification>, ICommandExecutor<GameStateChangedNotification>
    {
        private (int DisplayWidth, int DisplayHeight, int WindowWidth, int WindowHeight) _displaySize;

        private readonly GameSettings _gameSettings;
        private readonly UniversalRenderPipelineAsset _pipeline;
        private readonly RenderPipelineAsset _originalQualityPipeline;

        public UpscalingController Upscaling
        {
            get;
        }

        private readonly int _originalAdditionalShadowAtlasResolution;
        private readonly float _originalRenderScale;
        private bool _disposed;
        private readonly DisplayController _display;
        private bool _paused;
        private bool _focused;

        public IDisplaySettings DisplaySettings => _display;

        public RenderingSettingsManager(GameSettings gameSettings, UnityEngine.Camera mainCamera = null,
            Func<bool> mainPostProcessingRequired = null)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _display = new DisplayController(DisplayPlatformFactory.Create());
            _focused = Application.isFocused || Application.isEditor;
            Application.focusChanged += OnFocusChanged;

            _originalQualityPipeline = QualitySettings.renderPipeline;
            _pipeline = UnityEngine.Object.Instantiate(UniversalRenderPipeline.asset);
            _pipeline.name = "PAL3 Runtime Rendering";
            _pipeline.hideFlags = HideFlags.DontSave;
            for (int i = 0; i < _pipeline.upscalerOptions.Count; i++)
            {
                var option = _pipeline.upscalerOptions[i];
                if (option == null)
                    continue;
                var clone = UnityEngine.Object.Instantiate(option);
                clone.hideFlags = HideFlags.DontSave;
                clone.resolutionMode = UpscalerResolutionMode.CustomScaling;
                _pipeline.upscalerOptions[i] = clone;
            }
            // A backend compiled only on the target platform may have no serialized
            // options from the authoring platform. Keep a runtime copy for preset changes.
            foreach (var registration in UpscalerRegistry.s_RegisteredUpscalers.Values)
            {
                if (registration.OptionsType == null || _pipeline.upscalerOptions.Exists(option => option != null && option.GetType() == registration.OptionsType))
                    continue;
                var option = (UpscalerOptions)ScriptableObject.CreateInstance(registration.OptionsType);
                option.hideFlags = HideFlags.DontSave;
                option.resolutionMode = UpscalerResolutionMode.CustomScaling;
                _pipeline.upscalerOptions.Add(option);
            }
            QualitySettings.renderPipeline = _pipeline;
            Upscaling = new UpscalingController(gameSettings, _pipeline, mainCamera, mainPostProcessingRequired);
            _originalRenderScale = _pipeline.renderScale;
            _originalAdditionalShadowAtlasResolution = _pipeline.additionalLightsShadowmapResolution;
            ApplyShadowAtlasBudget();
            _pipeline.msaaSampleCount = 1;
            _displaySize = ReadDisplaySize();

            ApplyFrameRateLimit();

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        private void ApplyShadowAtlasBudget()
        {
            // Each point light needs six tiles at the tier selected by ToonLighting.CreateFireFill.
            int tilesPerAxis = Mathf.NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(_gameSettings.ActiveFireShadowBudget * 6)));
            int requiredResolution = tilesPerAxis * _pipeline.additionalLightsShadowResolutionTierMedium;
            int resolution = Math.Max(_originalAdditionalShadowAtlasResolution, requiredResolution);
            if (_pipeline.additionalLightsShadowmapResolution != resolution)
                _pipeline.additionalLightsShadowmapResolution = resolution;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Application.focusChanged -= OnFocusChanged;
            _display.Dispose();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            Upscaling.Dispose();
            if (_pipeline != null)
            {
                _pipeline.additionalLightsShadowmapResolution = _originalAdditionalShadowAtlasResolution;
                _pipeline.renderScale = _originalRenderScale;
                if (QualitySettings.renderPipeline == _pipeline)
                    QualitySettings.renderPipeline = _originalQualityPipeline;
                foreach (var option in _pipeline.upscalerOptions)
                    if (option != null)
                        option.Destroy();
                _pipeline.Destroy();
            }
        }

        public void Update(float deltaTime)
        {
            // A window can resize independently of the display, including in split screen.
            var size = ReadDisplaySize();
            if (_displaySize != size)
            {
                _displaySize = size;
                OnResolutionChanged();
            }

            if (_focused && !_paused)
            {
                ApplyFrameRateLimit();
                Upscaling.SampleFrame(_display);
            }
            Upscaling.Update();
        }

        private void ApplyFrameRateLimit()
        {
            _display.Update(Time.realtimeSinceStartupAsDouble, _gameSettings.TargetFrameRate, _gameSettings.VSyncCount);
            FrameRatePlan plan = _display.Plan;
            if (QualitySettings.vSyncCount != plan.VSyncCount)
                QualitySettings.vSyncCount = plan.VSyncCount;
            if (Application.targetFrameRate != plan.FrameRate)
                Application.targetFrameRate = plan.FrameRate;
        }

        private void OnFocusChanged(bool focused)
        {
            _focused = focused || Application.isEditor;
            _display.Invalidate();
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            _display.Invalidate();
        }

        private static (int DisplayWidth, int DisplayHeight, int WindowWidth, int WindowHeight) ReadDisplaySize() =>
            (Display.main.systemWidth, Display.main.systemHeight, Screen.width, Screen.height);

        private void OnResolutionChanged()
        {
            _display.Invalidate();
            Upscaling.OnDisplayResized();
        }

        public void Execute(GameStateChangedNotification command) => Upscaling.ResetHistory();

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName is nameof(_gameSettings.Upscaling) or nameof(_gameSettings.UpscalingQuality))
            {
                Upscaling.Invalidate();
            }
            else if (command.SettingName is nameof(GameSettings.ToonFireShadowBudget) or nameof(GameSettings.ToonFireShadows)
                or nameof(GameSettings.ToonRealtimeShadows) or nameof(GameSettings.ToonFireLighting)
                or nameof(GameSettings.ToonShadowStrength) or nameof(GameSettings.ToonFireIntensityScale)
                or nameof(GameSettings.ToonFireRangeScale))
            {
                ApplyShadowAtlasBudget();
            }
            else if (command.SettingName is nameof(_gameSettings.TargetFrameRate) or nameof(_gameSettings.VSyncCount))
            {
                // Explicit preferences apply immediately; focus/pause gating only suspends periodic refreshes.
                ApplyFrameRateLimit();
            }
            else if (command.SettingName == nameof(_gameSettings.ResolutionScale) && _gameSettings.UpscalingQuality == UpscalingQuality.Custom)
            {
                Upscaling.Invalidate();
            }
        }
    }
}
