// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/ModernEffect"
{
    Properties
    {
        [HideInInspector] _VapourLattice ("Vapour lattice", 2D) = "white" {}
    }
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+4"
            "RenderType" = "Transparent"
        }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZTest LEqual
            ZWrite Off
            Cull Off
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local_fragment _ PAL3_VAPOUR_LUT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #if defined(PAL3_VAPOUR_LUT)
            TEXTURE2D(_VapourLattice);
            SAMPLER(sampler_VapourLattice);
            #endif

            struct Vertex
            {
                float3 positionOS : POSITION;
                float4 stroke : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD1;
                float4 stroke : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings Vert(Vertex v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.positionOS = v.positionOS;
                o.stroke = v.stroke;
                o.color = v.color;
                return o;
            }

            float HashCell(float2 p)
            {
                float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float Vapour(float2 p)
            {
                float2 k = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                #if defined(PAL3_VAPOUR_LUT)
                // Keep the same smoothstep weights. Sample texel centres and
                // let the bilinear sampler do the two linear interpolations.
                float2 uv = (k + f + 128.5) * (1.0 / 256.0);
                return SAMPLE_TEXTURE2D_LOD(_VapourLattice, sampler_VapourLattice, uv, 0).r;
                #else
                return lerp(lerp(HashCell(k), HashCell(k + float2(1, 0)), f.x),
                    lerp(HashCell(k + float2(0, 1)), HashCell(k + 1.0), f.x), f.y);
                #endif
            }

            // Rotate successive octaves to keep the lattice out of the silhouette.
            float2 Turn(float2 p)
            {
                return float2(p.x + p.y, p.y - p.x) * 1.54;
            }

            float Billow(float2 q)
            {
                float a = Vapour(q);
                q = Turn(q) + 1.51 * a;
                float b = Vapour(q);
                q = Turn(q) + b;
                return a * 0.45 + b * 0.29 + Vapour(q) * 0.18 + Vapour(Turn(q)) * 0.08;
            }

            half4 Cloud(float2 p, float t, half4 ink)
            {
                float2 q = p * 2.34 + float2(t * 0.27, -t * 0.81);
                float d = Billow(q);
                float body = 1.0 - dot(p, p);
                float density = body * 0.79 + (d - 0.54) * 1.63;
                float cover = smoothstep(0.0, 0.43, body) * smoothstep(0.02, 0.87, density);
                float light = smoothstep(0.25, 0.78, d + p.y * 0.17);
                float rim = 1.0 - smoothstep(0.02, 0.28, abs(density - 0.32));
                ink.rgb *= 0.32 + light * 1.24 + rim * 0.31;
                ink.a = saturate(ink.a * cover);
                return half4(ink.rgb * ink.a, ink.a);
            }

            half3 Fire(float2 p, float t, half3 tint)
            {
                float h = p.y * 0.5 + 0.5;
                float2 q = p * float2(2.46, 1.51) - float2(0.0, 2.3 * t);
                float curl = Vapour(q * 0.68 + t * 0.27) - 0.5;
                q.x += curl * (1.7 + h);
                float plume = Billow(q);
                float shear = Vapour(float2(q.x * 3.15, q.y * 1.29 - t) + plume * 2.9);
                float axis = p.x + h * (curl + 0.91 * (plume - 0.5))
                    + 0.15 * sin(p.y * 5.7 - 6.4 * t + 4.0 * plume);
                float fuel = 0.97 - h * 1.18 - abs(axis) * 0.88 + (plume - 0.51) * 1.72
                    + (shear - 0.5) * (0.34 + h * 0.71);
                float heat = saturate(fuel);
                float edge = smoothstep(-0.09, 0.17, fuel) * smoothstep(0.0, 0.39, 1.0 - dot(p, p));
                half3 flame = lerp(tint * half3(0.54, 0.12, 0.08), half3(2.12, 0.61, 0.035), heat);
                return edge * lerp(flame, half3(2.8, 2.07, 0.64), smoothstep(0.55, 1.0, heat));
            }

            half Silk(float3 position, float across)
            {
                // Sample the same field on both sides of every strip joint.
                float2 q = float2(position.x + 0.67 * position.z, position.y - 0.48 * position.z);
                float eddy = Vapour(q * 5.2);
                float v = across + (eddy - 0.5) * 0.58;
                float striation = Vapour(float2(q.x + q.y, v * 1.93) * 7.8);
                float crest = exp2(-82.0 * (v - 0.19) * (v - 0.19));
                float vein = exp2(-260.0 * (v + 0.36) * (v + 0.36));
                return (1.0 - abs(across)) * (0.14 + 0.56 * striation + 1.3 * crest + 0.52 * vein)
                    * (0.29 + eddy);
            }

            half Fissure(float2 p, float t)
            {
                float r = length(p);
                float2 q = p * 3.7;
                float n = Billow(q + 0.09 * t);
                float crack = abs(Vapour(q * 1.4 + n) - 0.5);
                float core = 1.0 - smoothstep(0.0, 0.038 + fwidth(crack), crack);
                return (1.0 - smoothstep(0.43, 1.0, r)) * (0.14 + core * 1.9 + exp2(-21.0 * crack))
                    * smoothstep(0.31, 0.72, n);
            }

            half Seal(float2 p, float t)
            {
                float r = length(p);
                float w = max(fwidth(r), 0.002);
                float a = atan2(p.y, r < 0.0001 ? 1.0 : p.x + 0.00001) + t;
                float spokes = abs(frac(a * 1.27323954 + 0.5) - 0.5);
                float ring = min(abs(r - 0.68), abs(r - 0.93));
                float stroke = 1.0 - smoothstep(0.002, 0.006 + w, ring);
                float band = abs(r - 0.805);
                float bars = abs(frac((r - 0.805) * 19.0 + 0.5) - 0.5);
                float width = 0.18 + band * 0.9;
                float aa = clamp(fwidth(spokes), 0.002, 0.08);
                float gaps = smoothstep(0.033 - aa, 0.033 + aa, spokes) + smoothstep(0.84 - w, 0.84 + w, r);
                float marks = (1.0 - smoothstep(0.078 - w, 0.078 + w, band))
                    * (1.0 - smoothstep(width - aa, width + aa, spokes)) * saturate(gaps);
                stroke += marks * (1.0 - smoothstep(0.1, 0.15 + 15.0 * w, bars));
                stroke += 0.31 * exp2(-31.0 * ring);
                return stroke * (0.54 + 0.46 * sin(3.0 * a - 5.0 * t)) * saturate((1.0 - r) * 16.0);
            }

            half3 Mineral(float3 position, half3 baseColor)
            {
                float2 q = float2(position.x - 0.61 * position.z, position.y + position.z * 0.4);
                float bed = Vapour(4.3 * q);
                float2 grain = float2(9.0, 31.0) * q + bed * 2.7;
                float layer = Vapour(grain);
                float grit = Vapour(Turn(grain * 1.74));
                float seam = abs(Vapour(q * 9.03 + layer * 0.46) - 0.49);
                float vein = 1.0 - smoothstep(0.014, 0.049 + fwidth(seam), seam);
                half3 stone = lerp(baseColor * half3(0.36, 0.43, 0.57),
                    baseColor * 1.24 + half3(0.12, 0.086, 0.05), layer * 0.56 + bed * 0.44);
                return stone * (0.68 + 0.51 * grit) * (1.0 - 0.52 * vein);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.stroke.xy * 2.0 - 1.0;
                float brush = i.stroke.z;
                float t = i.stroke.w;
                half4 ink = i.color;
                half radial = saturate(1.0 - dot(p, p));
                // Solid and Mist use premultiplied coverage. The remaining
                // light strokes preserve the destination except for Cloud.
                bool pigment = brush < 0.5 || (brush > 5.5 && brush < 6.5);
                if (brush > 9.5)
                {
                    ink.rgb = Mineral(i.positionOS, ink.rgb);
                    pigment = true;
                }
                else if (brush > 8.5)
                {
                    ink.a *= Seal(p, t);
                }
                else if (brush > 7.5)
                {
                    ink.a *= Fissure(p, t);
                }
                else if (brush > 6.5)
                {
                    ink.a *= Silk(i.positionOS, p.y);
                }
                else if (brush > 5.5)
                {
                    ink.a *= radial * radial;
                }
                else if (brush > 3.5)
                {
                    // Both fire and cloud have zero coverage outside the disc.
                    // Skip the noise octaves there without clipping fragments.
                    UNITY_BRANCH
                    if (dot(p, p) >= 1.0)
                        return 0.0;
                    if (brush > 4.5)
                        return half4(Fire(p, t, ink.rgb) * saturate(ink.a), 0.0);
                    return Cloud(p, t, ink);
                }
                else if (brush > 2.5)
                {
                    half edge = saturate(1.0 - abs(p.y));
                    ink.a *= edge * (0.21h + 0.79h * edge);
                }
                else if (brush > 1.5)
                {
                    half radius2 = dot(p, p);
                    ink.a *= radial * radial * (0.35h + 0.75h / (1.0h + 10.0h * radius2));
                }
                half strength = pigment ? saturate(ink.a) : max(ink.a, 0.0h);
                return half4(ink.rgb * strength, pigment ? strength : 0.0h);
            }
            ENDHLSL
        }
    }
}
