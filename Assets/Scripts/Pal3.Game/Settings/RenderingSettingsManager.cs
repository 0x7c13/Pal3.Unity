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
    using Engine.Utilities;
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

        public RenderingSettingsManager(GameSettings gameSettings)
        {
            _gameSettings = Requires.IsNotNull(gameSettings, nameof(gameSettings));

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
            double refresh = DisplayFrameRate.RefreshRate;
            int requested = DisplayFrameRate.SettingsLimit(_gameSettings.TargetFrameRate, UnityEngineUtility.IsHandheldDevice());
            int vSync = DisplayFrameRate.VSyncForLimit(_gameSettings.VSyncCount, requested, refresh);
            if (QualitySettings.vSyncCount != vSync)
                QualitySettings.vSyncCount = vSync;
            AndroidDisplayRefreshRate.Apply(requested);
            int limit = requested;
            if (Application.targetFrameRate != limit)
                Application.targetFrameRate = limit;
        }

        private void OnResolutionChanged()
        {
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
                ApplyFrameRateLimit();
            }
            else if (command.SettingName == nameof(_gameSettings.ResolutionScale))
            {
                ApplyResolutionScale(_gameSettings.ResolutionScale);
            }
        }
    }
}
