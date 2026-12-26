// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using Engine.Display;

    public sealed partial class MainMenu
    {
        internal static string VSyncValue(bool configurable, int requested, int applied, bool traditional = false)
        {
            if (!configurable)
            {
                return traditional ? "由系統管理" : "由系统管理";
            }

            if (traditional)
                return requested <= 0 ? "關閉" : applied > 0 ? "開啟" : "僅軟體限幀";
            return requested <= 0 ? "关闭" : applied > 0 ? "开启" : "仅软件限帧";
        }

        private string NativeVSyncValue(bool traditional) => VSyncValue(_displaySettings.Capabilities.CanConfigureVSync,
            _gameSettings.VSyncCount, _displaySettings.Plan.VSyncCount, traditional);

        internal static string DisplayStatus(string upscaling, int requested, double adapted, DisplayCapabilities capabilities, bool traditional = false)
        {
            // iOS chooses the display-link cadence for a 90 fps cap. The conservative
            // interval estimate used by adaptive resolution is not a 60 fps limit.
            if (requested <= 0 || Math.Abs(requested - adapted) <= .25 ||
                FrameRatePolicy.IsIos90Cap(capabilities, requested))
                return upscaling;
            string target = traditional ? $"適配目標 {adapted:0.##} 幀" : $"适配目标 {adapted:0.##} 帧";
            return string.IsNullOrEmpty(upscaling) ? target : $"{upscaling} · {target}";
        }

        private void RefreshNativeDisplaySettings() => _options?.RefreshDisplay();
    }
}
