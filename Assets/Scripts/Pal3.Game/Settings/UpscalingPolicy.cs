// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using System;
    using System.Collections.Generic;

    public enum UpscalingMethod
    {
        Automatic = 0, Native = 1, Basic = 2, MetalFXTemporal = 3, MetalFXSpatial = 4,
        STP = 5, FSR1 = 6, DLSS = 7, FSR2 = 8, FSR3 = 9, FSR4 = 10,
    }

    public enum UpscalingPlatform
    {
        Desktop, AppleMobile, OtherMobile,
    }

    public enum UpscalingQuality
    {
        Custom = 0, Quality = 1, Balanced = 2, Performance = 3,
    }

    public enum InputPromptStyle
    {
        Automatic = 0, Keyboard = 1, Gamepad = 2, Touch = 3,
    }

    public static class UpscalingPolicy
    {
        public static readonly UpscalingMethod[] Methods = (UpscalingMethod[])Enum.GetValues(typeof(UpscalingMethod));

        public static string Id(UpscalingMethod method) => method switch
        {
            UpscalingMethod.MetalFXTemporal => "apple.metalfx-temporal",
            UpscalingMethod.MetalFXSpatial => "apple.metalfx-spatial",
            UpscalingMethod.STP => "unity.stp",
            UpscalingMethod.FSR1 => "amd.fsr1",
            UpscalingMethod.DLSS => "nvidia.dlss4",
            UpscalingMethod.FSR2 => "amd.fsr2",
            UpscalingMethod.FSR3 => "amd.fsr3",
            UpscalingMethod.FSR4 => "amd.fsr4",
            _ => "unity.bilinear",
        };

        public static string Label(UpscalingMethod method) => method switch
        {
            UpscalingMethod.Automatic => "自动（推荐）",
            UpscalingMethod.Native => "原生分辨率",
            UpscalingMethod.Basic => "普通缩放",
            UpscalingMethod.MetalFXTemporal => "MetalFX（时域）",
            UpscalingMethod.MetalFXSpatial => "MetalFX（空间）",
            UpscalingMethod.STP => "STP",
            UpscalingMethod.FSR1 => "FSR 1",
            UpscalingMethod.DLSS => "DLSS",
            UpscalingMethod.FSR2 => "FSR 2",
            UpscalingMethod.FSR3 => "FSR 3",
            UpscalingMethod.FSR4 => "FSR 4",
            _ => "普通缩放",
        };

        internal static bool HasNativePresets(UpscalingMethod method) => method is
            UpscalingMethod.DLSS or UpscalingMethod.FSR2 or UpscalingMethod.FSR3 or UpscalingMethod.FSR4;

        public static bool IsTemporal(UpscalingMethod method) => method is UpscalingMethod.MetalFXTemporal or
            UpscalingMethod.STP or UpscalingMethod.DLSS or UpscalingMethod.FSR2 or UpscalingMethod.FSR3 or UpscalingMethod.FSR4;

        public static bool RequiresPostProcessing(UpscalingMethod method) => IsTemporal(method) ||
            method is UpscalingMethod.FSR1 or UpscalingMethod.MetalFXSpatial;

        public static float Scale(UpscalingMethod method, UpscalingQuality quality, float custom) => method == UpscalingMethod.Native
            ? 1f : quality switch
            {
                UpscalingQuality.Quality => 2f / 3f,
                UpscalingQuality.Balanced => 1f / 1.7f,
                UpscalingQuality.Performance => .5f,
                _ => CustomScale(custom),
            };

        internal static float CustomScale(float scale)
        {
            if (!float.IsFinite(scale) || scale is <= 0 or > 1)
                return .75f;

            // Match URP's kRenderScaleThreshold before choosing a DLSS profile.
            return 1f - scale < .05f ? 1f : scale;
        }

        public static UpscalingMethod Resolve(UpscalingMethod requested, IReadOnlyCollection<UpscalingMethod> available,
            UpscalingPlatform platform = UpscalingPlatform.Desktop)
        {
            bool Contains(UpscalingMethod value)
            {
                foreach (UpscalingMethod candidate in available)
                    if (candidate == value)
                        return true;
                return false;
            }

            if (requested is UpscalingMethod.Native or UpscalingMethod.Basic)
                return requested;
            if (requested != UpscalingMethod.Automatic && Contains(requested))
                return requested;
            UpscalingMethod[] priority = platform switch
            {
                // Full-resolution temporal reconstruction can consume an entire 120 Hz frame on iOS.
                // Keep it available by explicit choice, and keep automatic selection stable across resizes.
                UpscalingPlatform.AppleMobile => new[] { UpscalingMethod.MetalFXSpatial },
                UpscalingPlatform.OtherMobile => new[] { UpscalingMethod.STP, UpscalingMethod.FSR1 },
                _ => new[] { UpscalingMethod.DLSS, UpscalingMethod.FSR4, UpscalingMethod.FSR3, UpscalingMethod.FSR2, UpscalingMethod.FSR1, UpscalingMethod.STP },
            };
            foreach (UpscalingMethod candidate in priority)
                if (Contains(candidate))
                    return candidate;
            return UpscalingMethod.Basic;
        }
    }
}
