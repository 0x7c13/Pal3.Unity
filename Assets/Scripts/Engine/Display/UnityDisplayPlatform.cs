// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using UnityEngine;
    using UnityEngine.Rendering;

    // Desktop follows the window's display without changing its system mode.
    // On iOS Unity reports the UIScreen maximum with ProMotion enabled; Unity
    // owns the display link, including temporary OS power/thermal restrictions.
    public sealed class UnityDisplayPlatform : IDisplayPlatform
    {
        private DisplayCapabilities _capabilities;

        public DisplayCapabilities ReadCapabilities()
        {
            double refresh = Screen.currentResolution.refreshRateRatio.value;
            DisplayPlatformKind kind = DisplayPlatformKind.Other;
            bool dividedVSync = false;
#if UNITY_STANDALONE && !UNITY_EDITOR
            double windowRefresh = Screen.mainWindowDisplayInfo.refreshRate.value;
            if (FrameRatePolicy.ValidRate(windowRefresh))
                refresh = windowRefresh;
            kind = DisplayPlatformKind.Desktop;
#elif UNITY_EDITOR
            kind = DisplayPlatformKind.Desktop;
#elif UNITY_IOS
            kind = DisplayPlatformKind.IOS;
#endif
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            dividedVSync = SystemInfo.graphicsDeviceType is GraphicsDeviceType.Direct3D11 or GraphicsDeviceType.OpenGLCore;
#endif
            if (_capabilities == null || _capabilities.CurrentRefreshRate != refresh ||
                _capabilities.SupportsDividedVSync != dividedVSync)
                _capabilities = new DisplayCapabilities(kind, refresh, modes: null, supportsDividedVSync: dividedVSync);
            return _capabilities;
        }

        public void Apply(FrameRatePlan plan)
        {
        }

        public void Invalidate()
        {
        }

        public void Dispose()
        {
        }
    }
}
