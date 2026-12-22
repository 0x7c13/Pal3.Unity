// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/WildlifeWater"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+3" }
        Pass
        {
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            float4 _LifeOrigin[16];
            float4 _LifeRight[16];
            float4 _LifeRipple[16];
            float4 _LifeForward[16];

            struct Output
            {
                float4 vertex : SV_POSITION;
                half4 data : TEXCOORD0; // Ripple coordinates, fog factor and geometry type.
                half4 tint : TEXCOORD1;
            };

            Output Vert(float3 v : POSITION, half4 color : COLOR)
            {
                // Fish use the low four bits. The ripple also sets bit 4.
                int tag = (int)round(color.a * 255.0);
                int kind = (int)floor(tag * (1.0 / 16.0));
                int index = tag - kind * 16;
                float4 o = _LifeOrigin[index];
                float4 r = _LifeRight[index];
                // Hidden slots share a batch with visible animals. Collapse them
                // before calculating lighting, wing deformation or water projection.
                if (r.w <= 0)
                {
                    Output hidden = (Output)0;
                    hidden.vertex = float4(2, 2, 0, 1);
                    return hidden;
                }
                float3 p = o.xyz;
                Output output = (Output)0;
                if (kind == 0)
                {
                    // Some lakes write opaque depth. Keep underwater parallax and project
                    // the moving mesh onto the water along the view ray for compositing.
                    float3 f = _LifeForward[index].xyz;
                    float back = saturate((0.52 - v.z) * 0.72);
                    v.x += (0.015 + 0.25 * back * back) * sin(o.w - 4.9 * back);
                    p += r.w * (r.xyz * v.x + cross(f, r.xyz) * v.y + f * v.z);
                    float3 ray = GetCameraPositionWS() - p;
                    float depth = _LifeForward[index].w - p.y;
                    p += ray * ((depth + 0.022) / max(0.15, ray.y));
                    half facing = saturate(ray.y * rsqrt(max(0.01, dot(ray, ray))));
                    half fade = smoothstep(0.12h, 0.63h, facing) * smoothstep(0.15, 0.35, ray.y);
                    output.tint = half4(color.rgb, fade * saturate(0.68 - depth * 0.96) * smoothstep(-0.10, 0.04, v.y));
                    output.vertex = TransformWorldToHClip(p);
                    output.data.z = ComputeFogFactor(output.vertex.z);
                    return output;
                }
                float4 ripple = _LifeRipple[index];
                if (ripple.w <= 0 || ripple.w >= 1.57)
                {
                    output.vertex = float4(2, 2, 0, 1);
                    return output;
                }
                float t = ripple.w / 1.57;
                p = ripple.xyz;
                p.xz += v.xy * (0.22 + t * 1.24);
                half alpha = saturate(r.w) * 0.42 * smoothstep(0, 0.1, t) * (1 - smoothstep(0.06, 1, t));
                output.vertex = TransformWorldToHClip(p);
                output.data = half4(v.xy, ComputeFogFactor(output.vertex.z), 1);
                output.tint = half4(0.80h, 0.93h, 0.96h, alpha);
                return output;
            }

            half4 Frag(Output i) : SV_Target
            {
                half alpha = i.tint.a;
                if (i.data.w > 0.5h)
                {
                    half d = dot(i.data.xy, i.data.xy);
                    alpha *= saturate(1 - abs(d - 0.82h) * 10);
                }
                return half4(MixFog(i.tint.rgb, i.data.z), alpha);
            }
            ENDHLSL
        }
    }
}
