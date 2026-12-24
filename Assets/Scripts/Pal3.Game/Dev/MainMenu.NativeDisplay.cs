// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Engine.Display;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private Button _nativeFrameRateButton;
        private Button _nativeVSyncButton;
        private IReadOnlyList<int> _frameRateChoices;
        private int _frameRatePage;

        internal static string VSyncValue(bool configurable, int requested, int applied)
        {
            if (!configurable)
            {
                return "由系统管理";
            }

            return requested <= 0 ? "关闭" : applied > 0 ? "开启" : "仅软件限帧";
        }

        private string NativeVSyncValue() => VSyncValue(_displaySettings.Capabilities.CanConfigureVSync,
            _gameSettings.VSyncCount, _displaySettings.Plan.VSyncCount);

        private string NativeFrameRateValue() =>
            _gameSettings.TargetFrameRate < 0 ? "自动" : _gameSettings.TargetFrameRate + " 帧";

        private string NativeRuntimeStatus() => DisplayStatus(SettingsUpscaling.Status(), _gameSettings.TargetFrameRate,
            _displaySettings.AdaptedFrameRate, _displaySettings.Capabilities);

        internal static string DisplayStatus(string upscaling, int requested, double adapted, DisplayCapabilities capabilities)
        {
            // iOS chooses the display-link cadence for a 90 fps cap. The conservative
            // interval estimate used by adaptive resolution is not a 60 fps limit.
            if (requested <= 0 || Math.Abs(requested - adapted) <= .25 ||
                FrameRatePolicy.IsIos90Cap(capabilities, requested))
                return upscaling;
            return $"{upscaling} · 适配目标 {adapted:0.##} 帧";
        }

        private void ShowFrameRateChoices(int page)
        {
            var rates = _displaySettings.AvailableRates;
            page = Math.Clamp(page, 0, (rates.Count - 1) / SettingsChoicePageSize);
            ShowSettingsChoices("帧率上限", rates.Select(rate =>
                (rate < 0 ? "自动（跟随屏幕）" : rate + " 帧", (Action)(() => _gameSettings.TargetFrameRate = rate))).ToArray(),
                page, ShowFrameRateChoices);
            _frameRateChoices = rates;
            _frameRatePage = page;
        }

        private void RefreshNativeDisplaySettings()
        {
            if (_nativeView?.IsVisible != true)
                return;

            if (_frameRateChoices != null)
            {
                // A monitor change can remove the entire last page. Keep focus for unrelated updates.
                var rates = _displaySettings.AvailableRates;
                if (!ReferenceEquals(rates, _frameRateChoices) && !_frameRateChoices.SequenceEqual(rates))
                    ShowFrameRateChoices(_frameRatePage);
                else
                    _frameRateChoices = rates;
                return;
            }

            if (_settingsRuntimeLabel == null)
                return;

            _settingsRuntimeLabel.text = NativeRuntimeStatus();
            RefreshSettingsUpscalingValue();
            UpdateSettingsValue(_nativeFrameRateButton, "帧率上限", NativeFrameRateValue());
            UpdateSettingsValue(_nativeVSyncButton, "垂直同步", NativeVSyncValue());
        }
    }
}
