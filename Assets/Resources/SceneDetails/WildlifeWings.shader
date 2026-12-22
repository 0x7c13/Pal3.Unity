// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/WildlifeWings"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+40" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            float4 _LifeOrigin[16];
            float4 _LifeRight[16];
            float4 _LifeForward[16];

            struct Output
            {
                float4 vertex : SV_POSITION;
                half3 color : COLOR;
                half fog : TEXCOORD0;
            };

            Output Vert(float3 v : POSITION, half4 color : COLOR, float3 localNormal : NORMAL)
            {
                // See Wildlife.Geometry. Kinds 0/1 are legacy body/wing,
                // 2 is a butterfly wing, 3/4 are feathered body/wing.
                int tag = (int)round(color.a * 255.0);
                int kind = (int)floor(tag * (1.0 / 16.0));
                int i = tag - kind * 16;
                float4 o = _LifeOrigin[i];
                float4 r = _LifeRight[i];
                // Hidden slots share a batch with visible animals. Collapse them
                // before calculating lighting, wing deformation or water projection.
                if (r.w <= 0)
                {
                    Output hidden = (Output)0;
                    hidden.vertex = float4(2, 2, 0, 1);
                    return hidden;
                }
                float3 f = _LifeForward[i].xyz;
                float3 up = cross(f, r.xyz);
                if (kind >= 3)
                {
                    if (kind == 4)
                    {
                        float side = sign(v.x);
                        float span = abs(v.x);
                        float hand = smoothstep(0.38, 1.25, span);
                        float fold = _LifeForward[i].w * hand;
                        float sn, cs;
                        sincos(o.w - 0.36 * fold, sn, cs);
                        float reach = max(0, span - 0.07);
                        float height = v.y;
                        v.x = side * (span + reach * (cs - 1) - height * sn);
                        v.y = reach * sn + height * cs;
                        v.z -= 0.14 * fold;
                        localNormal.xy = float2(cs * localNormal.x - side * sn * localNormal.y,
                                                side * sn * localNormal.x + cs * localNormal.y);
                    }
                    // Smooth the neck and breast and wrap the sun over the cambered wings.
                    half3 normalWS = r.xyz * localNormal.x + up * localNormal.y + f * localNormal.z;
                    half sun = saturate(0.44h + 0.56h * dot(normalWS, _MainLightPosition.xyz));
                    half sky = 0.68h + 0.095h * normalWS.y;
                    color.rgb *= sky + min(_MainLightColor.rgb, 1.25h) * (0.30h * sun);
                }
                else if (kind != 0)
                {
                    float span = abs(v.x);
                    float flex = kind == 1 ? 0.22 * span * sin(o.w * 2.0) : 0;
                    float sn, cs;
                    sincos(o.w + flex, sn, cs);
                    if (kind == 2)
                    {
                        // Thin wings catch the main light on either face. Shade at
                        // vertices so the butterflies need no shadow or texture pass.
                        half3 normal = up * cs - r.xyz * (sign(v.x) * sn);
                        half incidence = saturate(abs(dot(normal, _MainLightPosition.xyz)));
                        half3 sky = half3(0.54h, 0.56h, 0.60h);
                        half3 sun = min(_MainLightColor.rgb, 1.25h) * (0.12h + 0.22h * incidence);
                        color.rgb *= min(sky + sun, 0.96h);
                    }
                    v.x *= cs;
                    v.y += span * sn;
                    color.rgb *= 0.83 + 0.17 * cs;
                }
                float3 world = o.xyz + r.w * (r.xyz * v.x + up * v.y + f * v.z);
                Output output;
                output.vertex = TransformWorldToHClip(world);
                output.color = color.rgb;
                output.fog = ComputeFogFactor(output.vertex.z);
                return output;
            }

            half4 Frag(Output i) : SV_Target
            {
                return half4(MixFog(i.color, i.fog), 1);
            }
            ENDHLSL
        }
    }
}
