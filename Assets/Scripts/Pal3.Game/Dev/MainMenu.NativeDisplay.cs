// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using UnityEngine.UI;
    using TMPro;

    public sealed partial class MainMenu
    {
        private Button _nativeFrameRateButton;
        private Button _nativeVSyncButton;

        private string NativeVSyncLabel() => _gameSettings.VSyncCount <= 0
            ? "垂直同步：关闭"
            : _displaySettings.Plan.VSyncCount > 0 ? "垂直同步：开启" : "垂直同步：开启（当前软件限帧）";

        private string NativeFrameRateLabel()
        {
            int selected = _gameSettings.TargetFrameRate;
            double adapted = _displaySettings.AdaptedFrameRate;
            if (selected <= 0)
                return $"帧率上限：跟随屏幕（{adapted:0.##}帧）";
            return adapted == selected
                ? $"帧率上限：{selected}帧"
                : $"帧率上限：{selected}帧（适配{adapted:0.##}帧）";
        }

        private void RefreshNativeDisplaySettings()
        {
            if (_settingsRuntimeLabel != null)
            {
                _settingsRuntimeLabel.text = SettingsUpscaling.Status();
                RefreshSettingsUpscalingValue();
                if (_nativeFrameRateButton != null)
                    _nativeFrameRateButton.GetComponentInChildren<TextMeshProUGUI>().text = _gameSettings.TargetFrameRate < 0 ? "自动" : _gameSettings.TargetFrameRate + " 帧";
                if (_nativeVSyncButton != null)
                    _nativeVSyncButton.GetComponentInChildren<TextMeshProUGUI>().text = !_displaySettings.Capabilities.CanConfigureVSync ? "由系统管理" : _gameSettings.VSyncCount > 0 ? "开启" : "关闭";
                return;
            }
            if (_nativeFrameRateButton != null)
                UpdateNativeButtonLabel(_nativeFrameRateButton, NativeFrameRateLabel());
            if (_nativeVSyncButton != null)
                UpdateNativeButtonLabel(_nativeVSyncButton, NativeVSyncLabel());
        }
    }
}
