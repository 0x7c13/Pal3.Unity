// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/Underwater"
{
    Properties
    {
        _UnderwaterBumpMap ("Original signed bump map", 2D) = "gray" {}
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            TEXTURE2D(_UnderwaterBumpMap);
            float _UnderwaterPhase;
            float _UnderwaterHasUpdated;

            // URP's non-tile intermediate cameraColor uses BottomLeft on
            // every graphics API. Convert its semantic origin, not the API
            // macro used by Blit's fullscreen vertex generation.
            float2 ToCanonical(float2 uv)
            {
                return float2(uv.x, 1.0 - uv.y);
            }

            float2 FromCanonical(float2 uv)
            {
                return float2(uv.x, 1.0 - uv.y);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 sceneUV = ToCanonical(input.texcoord);
                float2 bumpUV = sceneUV;
                if (_UnderwaterHasUpdated > 0.5)
                    bumpUV.y = abs(sceneUV.y - sceneUV.x) + _UnderwaterPhase;
                // RGBA32 is linear, no mipmaps; q+128 was stored on the CPU.
                // This source never generates -128, so interpolation commutes
                // with signed /127 decoding. No normal-map or sRGB conversion.
                float2 encoded = SAMPLE_TEXTURE2D(_UnderwaterBumpMap, sampler_LinearRepeat, bumpUV).rg;
                float2 delta = (encoded * 255.0 - 128.0) / 127.0;
                float2 distortedUV = FromCanonical(sceneUV + delta * 0.01);
                return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, distortedUV);
            }
            ENDHLSL
        }
    }
}
