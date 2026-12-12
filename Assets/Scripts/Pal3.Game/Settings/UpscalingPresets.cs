// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Settings
{
    using UnityEngine.Rendering;
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
    using UnityEngine.NVIDIA;
#endif
#if ENABLE_AMD && ENABLE_AMD_MODULE
    using UnityEngine.AMD;
#endif

    internal static class UpscalingPresets
    {
        // Let the SDK choose the exact pixel dimensions for a named preset.
        // Custom scaling still needs a DLSS profile whose input range fits the request.
        internal static void Apply(UpscalerOptions options, UpscalingQuality quality, float scale)
        {
            if (options is null)
                return;

#if (ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE) || (ENABLE_AMD && ENABLE_AMD_MODULE)
            var mode = quality == UpscalingQuality.Custom
                ? UpscalerResolutionMode.CustomScaling : UpscalerResolutionMode.QualityMode;
#endif
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
            if (options is DLSSOptions dlss)
            {
                dlss.resolutionMode = mode;
                dlss.dlssQualityMode = quality switch
                {
                    UpscalingQuality.Performance => DLSSQuality.MaximumPerformance,
                    UpscalingQuality.Balanced => DLSSQuality.Balanced,
                    UpscalingQuality.Custom when scale >= 1f => DLSSQuality.DLAA,
                    UpscalingQuality.Custom when scale < (.5f + 1f / 1.7f) / 2f => DLSSQuality.MaximumPerformance,
                    UpscalingQuality.Custom when scale < (1f / 1.7f + 2f / 3f) / 2f => DLSSQuality.Balanced,
                    _ => DLSSQuality.MaximumQuality,
                };
                return;
            }
#endif
#if ENABLE_AMD && ENABLE_AMD_MODULE
            switch (options)
            {
                case FSR2Options fsr2:
                    fsr2.resolutionMode = mode;
                    fsr2.fsr2QualityMode = quality switch
                    {
                        UpscalingQuality.Performance => FSR2Quality.Performance,
                        UpscalingQuality.Balanced => FSR2Quality.Balanced,
                        _ => FSR2Quality.Quality,
                    };
                    return;
                case FSR3Options fsr3:
                    fsr3.resolutionMode = mode;
                    fsr3.fsr3QualityMode = quality switch
                    {
                        UpscalingQuality.Performance => FSR3Quality.Performance,
                        UpscalingQuality.Balanced => FSR3Quality.Balanced,
                        _ => FSR3Quality.Quality,
                    };
                    return;
                case FSR4Options fsr4:
                    fsr4.resolutionMode = mode;
                    fsr4.fsr4QualityMode = quality switch
                    {
                        UpscalingQuality.Performance => FSR4Quality.Performance,
                        UpscalingQuality.Balanced => FSR4Quality.Balanced,
                        _ => FSR4Quality.Quality,
                    };
                    return;
            }
#endif
            options.resolutionMode = UpscalerResolutionMode.CustomScaling;
        }
    }
}
