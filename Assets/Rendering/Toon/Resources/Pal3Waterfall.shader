// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/Waterfall"
{
    Properties
    {
        [HideInInspector] _ReceiveShadows ("Receive Shadows", Float) = 1
        _MainTex ("Stream mask", 2D) = "white" {}
        _Water ("Water pigment", Color) = (0.02, 0.52, 0.61, 1)
        _Sky ("Sky tint", Color) = (0.52, 0.82, 0.97, 1)
        _FlowBounds ("Base and height", Vector) = (0, 1, 0, 0)
        _FlowOrigin ("Sheet center and radius", Vector) = (0, 0, 0, 1)
        _Solid ("Opaque curtain", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_Solid]
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Flow
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #define PAL3_TOON_WATER
            #define PAL3_TOON_MATERIAL_FIELDS \
                half4 _Water; \
                half4 _Sky; \
                float4 _FlowOrigin; \
                float4 _FlowBounds; \
                float _Solid;
            #include "Assets/Rendering/Toon/Pal3ToonForward.hlsl"
            #include "Assets/Rendering/Toon/Pal3WaterCommon.hlsl"

            // Fields share the pool clock. Battles override it per renderer.
            float _Pal3WaterTime;

            ToonVaryings Vert(ToonAttributes input)
            {
                ToonVaryings o = ToonVertex(input);
                float2 range = input.lightmapUV;
                o.lightmapUV = _Solid > 0.5 ? float2(o.positionWS.y - _FlowBounds.x, _FlowBounds.y)
                    : float2(input.positionOS.y - range.x, range.y - range.x);
                return o;
            }

            half4 Flow(ToonVaryings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float height = max(0.1, i.lightmapUV.y);
                float y = i.lightmapUV.x;
                float drop = clamp(height - y, 0.0, height);
                // Project onto a camera-facing plane through the waterfall.
                // A column stays at the same screen X even on the curved Z34
                // wall and on sloping CVD sections. Inside the wall use its radius.
                float3 view = TransformWorldToView(i.positionWS);
                float3 center = TransformWorldToView(_FlowOrigin.xyz);
                float depth = max(-center.z, _FlowOrigin.w);
                float column = view.x * lerp(depth / max(0.01, -view.z), 1.0, unity_OrthoParams.w) - center.x;
                float x = column * lerp(1.85, 0.68, _Solid);
                // Distance from the lip increases downwards. All detail layers
                // share one accelerating travel time, with no lateral advection.
                float phase = sqrt(0.16 + drop * 0.204) - 0.4 - _Pal3WaterTime;
                float2 flow = float2(x, phase);
                float m = NoiseWater(flow * float2(0.68, 1.86));
                float n = NoiseWater(flow * float2(1.61, 3.91) + float2(3.7, 0.86 * m));
                float k = NoiseWater(flow * float2(2.81, 5.73) + float2(0.72, 0.71 * n));
                float curl = sin(2.83 * x + 3.7 * m + 2.35 * n + 1.47 * k);
                half sheet = 0.44 * m + 0.33 * n + 0.23 * k;
                half3 color = WaterBodyColor(_Water.rgb, 1.0 - 0.68 * sheet);
                color += 0.045 * (k - 0.5) + 0.024 * curl;
                half sheen = smoothstep(0.47, 0.84, sheet + 0.12 * curl);
                color = lerp(color, _Sky.rgb, 0.028 + 0.21 * sheen);

                float ribbon = abs(curl);
                half shine = (1.0 - smoothstep(0.03, 0.21 + 0.45 * fwidth(ribbon), ribbon))
                    * smoothstep(0.48, 0.78, 0.62 * n + 0.38 * k);
                float spray = NoiseWater(flow * float2(4.2, 6.8) + float2(2.1, k));
                float impact = 1.0 - smoothstep(0.0, min(2.1, height * 0.32), y - 0.42 * (spray - 0.4));
                half foam = impact * smoothstep(0.1, 0.87, spray + 0.28 * n);
                // Short jets rise and fall at the foot while the sheet keeps falling.
                float splash = 0.0;
                UNITY_BRANCH
                if (y > -0.1 && y < 1.6)
                {
                    float lane = column * 5.4;
                    float seed = WaterHash(float2(floor(lane), 3.7));
                    float age = frac(_Pal3WaterTime * (1.7 + seed) + 9.0 * seed);
                    float peak = min(1.34, height * 0.2) * (0.28 + 0.72 * seed);
                    float arc = 4.0 * peak * age * (1.0 - age);
                    float bead = length(float2(frac(lane) - 0.5, (y - arc) * 2.8));
                    splash = (1.0 - smoothstep(0.04, 0.43, bead)) * (1.0 - age);
                    foam += 0.68 * splash + 0.42 * (1.0 - smoothstep(0.0, 0.62, y)) * spray;
                }
                // The shallow shelf shows more of the neutral rock and less
                // saturated water than the thick center of the stream.
                half lip = 1.0 - smoothstep(0.08, min(1.4, height * 0.3) + 0.1, drop);
                half3 shelf = Luminance(color) * half3(1.02, 0.92, 0.77);
                color = lerp(color, shelf, (0.23 + 0.55 * lip) * (1.0 - _Solid));
                half white = 0.42 * shine + foam * 0.52 + 0.38 * smoothstep(0.75, 0.92, sheet + 0.12 * k);
                color = lerp(color, lerp(_Sky.rgb, half3(0.93, 0.98, 0.94), 0.68), saturate(white));
                color *= ShadeToon(half3(1, 1, 1), half3(1, 1, 1), i.positionCS, i.positionWS, half3(0, 1, 0));
                color = lerp(MixFog(color, i.fogFactor), color, _Pal3FogReduction);
                UNITY_BRANCH
                if (_Solid > 0.5)
                    return half4(ApplyPal3PlaneFog(color, i.positionWS), 1.0);

                // Keep the original banks, but ignore the CVD's animated V.
                // Some scenes scroll it in the opposite direction.
                half mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, float2(i.uv.x, phase * 0.75)).a;
                // Let the river bed and the receiving pool show through the
                // thinner folds, tapering off below the broken foam line.
                float wash = (spray - 0.5) * 0.36 + (k - 0.5) * 0.26;
                half foot = smoothstep(-0.1, min(0.8, height * 0.2), y + wash);
                // At the brink a continuous layer of water covers the rock shelf.
                // Farther down, the sheet separates into translucent folds.
                half veil = saturate(mask * (0.26 + 0.55 * sheet + 0.88 * white + 0.15 * curl));
                veil = lerp(veil, saturate(mask * 1.15), lip);
                half alpha = saturate(veil * foot + mask * splash);
                return half4(ApplyPal3PlaneFog(color, i.positionWS), alpha);
            }
            ENDHLSL
        }
    }
}
