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
    using UnityEngine;
    using UnityEngine.Rendering.Universal;

    public sealed class RenderingSettingsManager : IDisposable,
        ICommandExecutor<SettingChangedNotification>
    {
        private int _mainDisplayWidth;
        private int _mainDisplayHeight;

        private readonly GameSettings _gameSettings;
        private readonly MultisampleAntiAliasing _antiAliasing;
        private readonly UniversalRenderPipelineAsset _pipeline;
        private readonly int _originalAdditionalShadowAtlasResolution;
        private readonly float _originalRenderScale;
        private bool _disposed;
        private readonly DisplayController _display;
        private bool _paused;
        private bool _focused;

        public IDisplaySettings DisplaySettings => _display;

        public RenderingSettingsManager(GameSettings gameSettings)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));
            _display = new DisplayController(DisplayPlatformFactory.Create());
            _focused = Application.isFocused || Application.isEditor;
            Application.focusChanged += OnFocusChanged;

            _pipeline = UniversalRenderPipeline.asset;
            _originalRenderScale = _pipeline.renderScale;
            _originalAdditionalShadowAtlasResolution = _pipeline.additionalLightsShadowmapResolution;
            ApplyShadowAtlasBudget();
            _antiAliasing = new MultisampleAntiAliasing(_gameSettings.AntiAliasing);
            _mainDisplayWidth = Display.main.systemWidth;
            _mainDisplayHeight = Display.main.systemHeight;

            ApplyCurrentSettings(_gameSettings);

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        private void ApplyCurrentSettings(GameSettings settings)
        {
            ApplyFrameRateLimit();
            ApplyResolutionScale(settings.ResolutionScale);
        }

        private void ApplyShadowAtlasBudget()
        {
            // Each point-light shadow needs six tiles at the fire lights' Low tier.
            int tilesPerAxis = Mathf.NextPowerOfTwo(Mathf.CeilToInt(Mathf.Sqrt(_gameSettings.ToonFireShadowBudget * 6)));
            int requiredResolution = tilesPerAxis * _pipeline.additionalLightsShadowResolutionTierLow;
            _pipeline.additionalLightsShadowmapResolution = Math.Max(_originalAdditionalShadowAtlasResolution, requiredResolution);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Application.focusChanged -= OnFocusChanged;
            _display.Dispose();
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            _antiAliasing.Dispose();
            if (_pipeline != null)
            {
                _pipeline.additionalLightsShadowmapResolution = _originalAdditionalShadowAtlasResolution;
                _pipeline.renderScale = _originalRenderScale;
            }
        }

        public void Update(float deltaTime)
        {
            if (_focused && !_paused)
                ApplyFrameRateLimit();
            // This could happen on Android foldable devices
            if (_mainDisplayWidth != Display.main.systemWidth ||
                _mainDisplayHeight != Display.main.systemHeight)
            {
                _mainDisplayWidth = Display.main.systemWidth;
                _mainDisplayHeight = Display.main.systemHeight;
                OnResolutionChanged();
            }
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

        private void OnResolutionChanged()
        {
            _display.Invalidate();
            ApplyResolutionScale(_gameSettings.ResolutionScale);
        }

        private void ApplyResolutionScale(float scale)
        {
            // Scale the 3D scene, retaining native resolution for the overlay UI.
            _pipeline.renderScale = scale;
        }

        public void Execute(SettingChangedNotification command)
        {
            if (command.SettingName == nameof(_gameSettings.ToonFireShadowBudget))
            {
                ApplyShadowAtlasBudget();
            }
            else if (command.SettingName == nameof(_gameSettings.AntiAliasing))
            {
                _antiAliasing.Apply(_gameSettings.AntiAliasing);
            }
            else if (command.SettingName is nameof(_gameSettings.TargetFrameRate) or nameof(_gameSettings.VSyncCount))
            {
                // Explicit preferences apply immediately; focus/pause gating only suspends periodic refreshes.
                ApplyFrameRateLimit();
            }
            else if (command.SettingName == nameof(_gameSettings.ResolutionScale))
            {
                ApplyResolutionScale(_gameSettings.ResolutionScale);
            }
        }
    }
}
