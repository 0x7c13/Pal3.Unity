// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/SceneDetailSurface"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _Style ("Material", Float) = 1
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert_img
            #pragma fragment Resample
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Style;

            float Grain(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.11369, 0.13787));
                p3 += dot(p3, p3.yzx + 19.19);
                return frac((p3.x + p3.y) * p3.z) - 0.5;
            }

            float Noise(float2 uv, float2 cells)
            {
                float2 p = uv * cells;
                float2 k = floor(p);
                float2 f = smoothstep(0, 1, frac(p));
                float2 a = k - floor(k / cells) * cells;
                float2 b = (k + 1) - floor((k + 1) / cells) * cells;
                return lerp(lerp(Grain(a), Grain(float2(b.x, a.y)), f.x),
                            lerp(Grain(float2(a.x, b.y)), Grain(b), f.x), f.y);
            }

            // Fracture lines in the warped stone domain. Return a dark cut and a lit lip.
            float Fault(float2 uv, float2 cells, float width)
            {
                float2 p = uv * cells;
                float2 f = frac(p);
                float2 first = 4;
                [unroll]
                for (int i = -1; i <= 1; i++)
                {
                    [unroll]
                    for (int j = -1; j <= 1; j++)
                    {
                        float2 cell = float2(i, j);
                        float2 k = floor(p) + cell;
                        k -= floor(k / cells) * cells;
                        float2 q = cell + .5 + .83 * float2(Grain(k), Grain(k.yx + 12)) - f;
                        float d = dot(q, q);
                        first = float2(min(first.x, d), min(first.y, max(first.x, d)));
                    }
                }
                float gap = (first.y - first.x) / width;
                return smoothstep(.45, 1.3, gap) * 1.45 - 1 - .45 * smoothstep(1.3, 2.2, gap);
            }

            half4 Resample(v2f_img input) : SV_Target
            {
                float2 stepUV = _MainTex_TexelSize.xy;
                float2 p = input.uv * _MainTex_TexelSize.zw;
                float2 f = frac(p - 0.5);
                float2 uv = input.uv + (smoothstep(0, 1, f) - f) * stepUV * .53;
                half4 source = tex2D(_MainTex, uv);
                half3 left = tex2D(_MainTex, uv - float2(stepUV.x, 0)).rgb;
                half3 right = tex2D(_MainTex, uv + float2(stepUV.x, 0)).rgb;
                half3 bottom = tex2D(_MainTex, uv - float2(0, stepUV.y)).rgb;
                half3 top = tex2D(_MainTex, uv + float2(0, stepUV.y)).rgb;
                half3 blur = (left + right + top + bottom) * .25;
                half3 edge = clamp((source.rgb - blur) * .95, -.075, .075);
                half3 color = source.rgb + edge;
                float fine = Grain(floor(input.uv * 1024));
                float rough = Noise(input.uv, 167);
                float patch = Noise(input.uv, 19);
                float mid = Noise(input.uv, 61);
                float relief = dot((bottom - top + left - right), half3(.23, .47, .12));
                if (_Style == 5)
                {
                    // Soft sand ripples with scattered grains.
                    float dune = Noise(input.uv, float2(9, 41));
                    float ripple = sin(6.283185 * (input.uv.y * 49 + patch * 1.7 + dune * .18));
                    color *= 1 + .052 * ripple + .17 * fine + .085 * rough;
                    color += half3(.023, .018, .009) * smoothstep(.34, .48, fine);
                }
                else if (_Style == 6)
                {
                    float2 q = input.uv + float2(mid, patch) * .017;
                    float wet = smoothstep(-.2, .28, patch + mid * .37);
                    float fissure = Fault(q, float2(12, 16), .034);
                    color *= 1 + .1 * rough + .09 * fine - .076 * wet + .17 * fissure * (1 - wet);
                    color += half3(.021, .018, .013) * mid;
                }
                else if (_Style == 7)
                {
                    float2 q = input.uv + float2(rough, mid) * .004;
                    float grit = Fault(q, float2(49, 58), .096);
                    float pit = smoothstep(.27, .49, rough + fine * .35);
                    color *= 1 + .28 * grit + .21 * rough - .17 * pit + .14 * fine;
                    color += clamp(relief * .23, -.044, .044);
                }
                else if (_Style == 2)
                {
                    // Run fibres along the dominant grain direction of the plank atlases.
                    float2 q = input.uv;
                    q.x += .016 * Noise(q, float2(7, 3)) + .002 * Noise(q, float2(36, 12));
                    float ring = sin(6.283185 * (q.x * 76 + .74 * Noise(q, float2(31, 5))));
                    float fiber = Noise(q, float2(343, 19));
                    float split = smoothstep(.26, .48, fiber + ring * .08);
                    color *= 1 + .08 * ring + .34 * fiber - .21 * split + fine * .083;
                    color += relief * .14 + half3(.045, .018, -.006) * patch;
                }
                else if (_Style == 3)
                {
                    float2 q = input.uv;
                    q.x += patch * .018 + mid * .004;
                    float tuft = Noise(q, float2(248, 79));
                    float leaf = smoothstep(.12, .39, tuft + rough * .43);
                    float grass = saturate(12 * (color.g - color.r) + .31);
                    color *= 1 + .21 * mid + .16 * rough + .17 * fine + grass * (.29 * tuft + .22 * leaf);
                    color += grass * half3(.052, .065, .005) * leaf;
                }
                else
                {
                    float2 q = input.uv + float2(patch, Noise(input.uv + .34, 16)) * .021
                        + float2(mid, rough) * .006;
                    bool rock = _Style == 4;
                    float crack = Fault(q, rock ? float2(7, 11) : float2(17, 24), rock ? .027 : .032);
                    float amount = rock ? .39 : .21 * smoothstep(.01, .29, patch + mid * .3);
                    float pit = smoothstep(.33, .54, rough + .31 * fine);
                    float moss = smoothstep(.12, .48, patch + mid * .54 + rough * .36);
                    color *= 1 + crack * amount + .14 * fine + .16 * rough + .1 * mid - .23 * pit;
                    color += clamp(relief * .27, -.055, .055);
                    if (rock)
                    {
                        color = lerp(color, color * half3(.68, .93, .52) + half3(.05, .085, .01), moss);
                    }
                }
                return half4(saturate(color), source.a);
            }
            ENDHLSL
        }
    }
}
