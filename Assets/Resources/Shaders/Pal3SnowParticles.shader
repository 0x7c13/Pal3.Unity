// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/SnowParticles"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+90" "RenderType" = "Transparent" }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One OneMinusSrcAlpha
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SnowMotion;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half2 corner : TEXCOORD0;
                half2 opacity : TEXCOORD1;
            };

            Varyings Vert(float3 seed : POSITION, float2 corner : TEXCOORD0, float4 variation : COLOR)
            {
                float t = _SnowMotion.w;
                float phase = variation.x * TWO_PI;
                float2 flutter = sin(float2(1.0, 1.47) * (t * (0.76 + variation.y * 0.55)) + phase);
                float2 drift = _SnowMotion.xy * (t * (0.72 + variation.z * 0.56)) + flutter * 0.34;
                float drop = t * _SnowMotion.z * (0.68 + 0.64 * variation.y);
                float3 eye = GetObjectToWorldMatrix()._m03_m13_m23;
                // Select the closest periodic copy of each world-space flake.
                // Fade before wrapping so a pan never exposes a spawning edge.
                float3 offset = (frac(seed + (float3(drift.x, -drop, drift.y) - eye) / 36.0 + 0.5) - 0.5) * 36.0;
                float3 view = TransformWorldToView(eye + offset);
                float depth = -view.z;
                float edge = Max3(abs(offset.x), abs(offset.y), abs(offset.z));
                float fade = saturate((18.0 - edge) * 0.28) * saturate((depth - 1.35) * 0.52);
                float radius = min(0.026 + 0.055 * variation.w * variation.w, max(0.0, depth) * 0.009);
                view.xy += corner * float2(1.0, 0.86 + 0.14 * flutter.x) * radius;

                Varyings o;
                o.positionCS = mul(UNITY_MATRIX_P, float4(view, 1.0));
                o.corner = corner;
                o.opacity = half2(fade * (0.58 + 0.36 * variation.z), saturate(1.0 - depth * 0.045));
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half r2 = dot(i.corner, i.corner);
                half core = 1.0h - smoothstep(0.06h, 0.54h, r2);
                half halo = saturate(1.0h - r2);
                half alpha = (0.70h * core + 0.30h * halo) * i.opacity.x;
                half3 ice = lerp(half3(0.72h, 0.83h, 0.97h), half3(1.0h, 1.0h, 1.0h), core);
                return half4(ice * alpha * (1.0h + i.opacity.y * 0.09h), alpha);
            }
            ENDHLSL
        }
    }
}
