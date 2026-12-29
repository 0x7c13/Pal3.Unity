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
        // Saved preferences use these IDs. Leave the former Automatic value (0) unassigned.
        Native = 1, Basic = 2, MetalFXTemporal = 3, MetalFXSpatial = 4,
        STP = 5, FSR1 = 6, DLSS = 7, FSR2 = 8, FSR3 = 9, FSR4 = 10,
    }

    public enum UpscalingQuality
    {
        Custom = 0, Quality = 1, Balanced = 2, Performance = 3, Adaptive = 4,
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

        public static string Label(UpscalingMethod method, bool traditional = false) => method switch
        {
            UpscalingMethod.Native => traditional ? "原生解析度" : "原生分辨率",
            UpscalingMethod.Basic => traditional ? "普通縮放" : "普通缩放",
            UpscalingMethod.MetalFXTemporal => traditional ? "MetalFX（時域）" : "MetalFX（时域）",
            UpscalingMethod.MetalFXSpatial => traditional ? "MetalFX（空間）" : "MetalFX（空间）",
            UpscalingMethod.STP => "STP",
            UpscalingMethod.FSR1 => "FSR 1",
            UpscalingMethod.DLSS => "DLSS",
            UpscalingMethod.FSR2 => "FSR 2",
            UpscalingMethod.FSR3 => "FSR 3",
            UpscalingMethod.FSR4 => "FSR 4",
            _ => traditional ? "普通縮放" : "普通缩放",
        };

        internal static bool SupportsAdaptive(UpscalingMethod method) =>
            method is UpscalingMethod.Basic or UpscalingMethod.FSR1;

        internal static bool HasNativePresets(UpscalingMethod method) => method is
            UpscalingMethod.DLSS or UpscalingMethod.FSR2 or UpscalingMethod.FSR3 or UpscalingMethod.FSR4;

        public static bool IsTemporal(UpscalingMethod method) => method is UpscalingMethod.MetalFXTemporal or
            UpscalingMethod.STP or UpscalingMethod.DLSS or UpscalingMethod.FSR2 or UpscalingMethod.FSR3 or UpscalingMethod.FSR4;

        // URP skips spatial MetalFX at native size. Temporal methods and FSR 1 can
        // still perform anti-aliasing or sharpening there.
        public static bool RequiresPostProcessing(UpscalingMethod method, float renderScale = 0f) =>
            IsTemporal(method) || method == UpscalingMethod.FSR1 ||
            method == UpscalingMethod.MetalFXSpatial && renderScale < 1f;

        public static float Scale(UpscalingMethod method, UpscalingQuality quality, float custom) => method == UpscalingMethod.Native
            ? 1f : quality switch
            {
                UpscalingQuality.Quality or UpscalingQuality.Adaptive => 2f / 3f,
                UpscalingQuality.Balanced => 1f / 1.7f,
                UpscalingQuality.Performance => .5f,
                _ => CustomScale(custom),
            };

        internal static float CustomScale(float scale)
        {
            if (!float.IsFinite(scale) || scale is <= 0 or > 1)
                return .75f;

            // Match URP's minRenderScale and kRenderScaleThreshold before choosing a DLSS profile.
            return 1f - scale < .05f ? 1f : Math.Max(.1f, scale);
        }

        public static UpscalingMethod Resolve(UpscalingMethod requested, IReadOnlyCollection<UpscalingMethod> available)
        {
            if (requested is UpscalingMethod.Native or UpscalingMethod.Basic)
                return requested;

            foreach (UpscalingMethod candidate in available)
            {
                if (candidate == requested)
                    return requested;
            }

            return UpscalingMethod.Basic;
        }
    }
}
