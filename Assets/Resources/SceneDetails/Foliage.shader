// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/Scene Details"
{
    Properties
    {
        _Mineral ("Mineral grain", 2D) = "gray" {}
        _Stone ("Local rock surface", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+1" "RenderType" = "Opaque" }
        Cull Off
        HLSLINCLUDE
        #pragma multi_compile_local _ PAL3_DETAIL_INSTANCED
        #pragma multi_compile_local_vertex _ PAL3_TRAIL_GRID
        #pragma target 4.5 PAL3_DETAIL_INSTANCED
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Resources/Shaders/Pal3PlaneFog.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_Mineral);
        SAMPLER(sampler_Mineral);
        TEXTURE2D(_Stone);
        SAMPLER(sampler_Stone);

        float4 _PlantFoot;
        float4 _PlantStep;
        float4 _PlantTail;
        #if defined(PAL3_DETAIL_INSTANCED) && defined(PAL3_TRAIL_GRID)
        StructuredBuffer<float4> _PlantGrid;
        #endif

        float4 TrailOffset(float4 offset, float4 segment)
        {
            float4 axis = float4(segment.xyz, .5);
            return offset - axis * saturate(dot(offset, axis) * segment.w);
        }

        float3 TrailContact(float3 delta, float4 stepVector, float4 tail)
        {
            delta.y *= 1.75;
            float4 a = TrailOffset(float4(delta, 0), stepVector);
            float4 b = TrailOffset(float4(delta - stepVector.xyz, -.5), tail);
            float da = dot(a, a);
            float db = dot(b, b);
            float2 side = lerp(a.xz, b.xz, saturate(.5 + 5 * (da - db)));
            return float3(side, saturate(1 - min(da, db)));
        }

        void BendPlant(inout float3 p, float3 root, float mode, float weight, inout float wind)
        {
            if (mode == 0 || weight <= 0 || weight > .8)
            {
                return;
            }
            #if defined(PAL3_DETAIL_INSTANCED) && defined(PAL3_TRAIL_GRID)
            // Match PlantTrailGrid. Only visit this cell. Overlapping footprints
            // take the strongest contact instead of adding unbounded displacement.
            int2 cell = (int2)floor(root.xz * .25) & 15;
            int index = (int)_PlantGrid[cell.y * 4 + (cell.x >> 2)][cell.x & 3];
            UNITY_BRANCH
            if (index == 0)
            {
                return;
            }
            float3 hit = 0;
            UNITY_LOOP
            while (index > 0)
            {
                float4 foot = _PlantGrid[index];
                float3 candidate = TrailContact(root - foot.xyz, _PlantGrid[index + 1], _PlantGrid[index + 2]);
                hit = candidate.z > hit.z ? candidate : hit;
                index = (int)foot.w;
            }
            #else
            float3 delta = root - _PlantFoot.xyz;
            UNITY_BRANCH
            if (dot(delta, delta) >= _PlantFoot.w)
            {
                return;
            }
            float3 hit = TrailContact(delta, _PlantStep, _PlantTail);
            #endif
            float height = max(0, p.y - root.y);
            float flex = saturate(weight * 5) * smoothstep(0, 1, hit.z);
            p.xz += hit.xy * rsqrt(dot(hit.xy, hit.xy) + .025) * (min(.34, height * .74) * flex);
            wind *= 1 - .7 * flex;
            p.y -= min(.32, height * (mode > 0 ? .72 : .22)) * flex;
        }

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 world : TEXCOORD0;
            half4 color : COLOR;
            half3 normal : TEXCOORD1;
            half fog : TEXCOORD2;
        };

        #include "DetailLighting.hlsl"

        #if defined(PAL3_DETAIL_INSTANCED)
        #include "Assets/Rendering/Toon/Pal3DetailInstance.hlsl"
        float4 _DetailLodEye;

        Varyings Vert(float3 positionOS : POSITION, float4 pigment : COLOR, float3 normal : NORMAL, uint id : SV_InstanceID)
        {
            Varyings output;
            InstanceData item = VisibleInstance(id);
            float3x3 basis = float3x3(item.x.xyz, item.y.xyz, item.z.xyz);
            float3 origin = float3(item.x.w, item.y.w, item.z.w);
            // Negative W is a plant fade endpoint. Stone contact retains positive W.
            float scale = 1;
            if (item.style.w < 0)
            {
                float end = -item.style.w;
                float d = distance(origin, _DetailLodEye.xyz) * _DetailLodEye.w;
                // Culling operates on cells. Every vertex in this instance shares the same root.
                UNITY_BRANCH
                if (d >= end)
                {
                    output = (Varyings)0;
                    output.positionCS = float4(2, 0, 0, 1);
                    return output;
                }
                scale = 1 - smoothstep(end * .60, end, d);
            }
            float3 p = mul(basis, positionOS * scale) + origin;
            float3 motion = float3(item.style.z > .5 ? p.xz : origin.xz, item.style.y * scale);
            float mode = item.style.z;
            float rootY = mode > 0 ? p.y - positionOS.y * basis[1][1] * scale : origin.y;
            pigment.rgb = saturate(floor(round(pigment.rgb * 255) * item.style.x) / 255);
            output.normal = normalize(mul(basis, normal));
        #else
        Varyings Vert(float3 positionOS : POSITION, half4 pigment : COLOR, half3 normal : NORMAL, float3 motion : TEXCOORD0)
        {
            Varyings output;
            float3 p = TransformObjectToWorld(positionOS);
            output.normal = TransformObjectToWorldNormal(normal);
            float mode = abs(motion.z) >= 4 ? sign(motion.z) : 0;
            float rootY = p.y - frac(abs(motion.z)) * 32;
            motion.z = mode != 0 ? (floor(abs(motion.z)) - 4) / 512 : motion.z;
        #endif
            BendPlant(p, float3(motion.x, rootY, motion.y), mode, pigment.a, motion.z);
            // Combine a traveling breeze with slower gusts and a small transverse ripple.
            float t = DetailWindTime();
            float along = dot(motion.xy, float2(.85, .52));
            float across = dot(motion.xy, float2(-.52, .85));
            float wave = along * .89 - t * 1.98 + .42 * sin(across * .71 + t * .75);
            float gust = .74 + .26 * sin(along * .32 + across * .15 - t * .95);
            float flutter = sin(across * 6.7 + along * 2.35 - t * 3.86);
            float bend = (pigment.a > .80 ? 0 : pigment.a) * motion.z * gust;
            p.xz += bend * (float2(.135, .079) * (.23 + sin(wave)) +
                float2(-.021, .029) * flutter);
            output.positionCS = TransformWorldToHClip(p);
            output.world = p;
            output.color = pigment;
            output.fog = ComputeFogFactor(output.positionCS.z);
            return output;
        }

        ENDHLSL

        Pass
        {
            Tags { "LightMode" = "UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local_fragment _ PAL3_PLANT_ONLY
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            // Blend three projections on broken faces without stretching the grain down a cliff.
            half3 Mineral(half3 pigment, float3 world, half3 normal)
            {
                half3 weights = normal * normal;
                weights *= weights;
                weights /= max(.001, dot(weights, half3(1, 1, 1)));
                float3 p = world * .86;
                half strata = SAMPLE_TEXTURE2D(_Mineral, sampler_Mineral, p.zy).r * weights.x
                    + SAMPLE_TEXTURE2D(_Mineral, sampler_Mineral, p.xz).r * weights.y
                    + SAMPLE_TEXTURE2D(_Mineral, sampler_Mineral, p.xy).r * weights.z;
                float2 detail = float2(p.x + p.z * .59, p.y - p.z * .83);
                half grit = SAMPLE_TEXTURE2D(_Mineral, sampler_Mineral, detail * 3.7).r;
                half quartz = smoothstep(.68, .92, strata);
                half seam = 1 - smoothstep(.13, .39, strata);
                half shade = .94 + .83 * (strata - .5) + .42 * (grit - .5);
                return pigment * (shade - .23 * seam) + half3(.14, .13, .105) * quartz;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.world));
                half diffuse = abs(dot(input.normal, sun.direction));
                half3 illumination = DetailAmbient(half3(0.54, 0.59, 0.65)) +
                    sun.color * sun.shadowAttenuation * (0.21 + 0.37 * diffuse);
                half3 color = input.color.rgb;
                #if !defined(PAL3_PLANT_ONLY)
                if (input.color.a > .80 && input.color.a < .93)
                {
                    float2 uv = color.rg;
                    float seed = color.b * 37;
                    float along = uv.x * 17 + seed;
                    float across = uv.y * 62 + sin(along * .79) + .65 * sin(uv.x * 31 + seed);
                    float ring = sin(across + 1.4 * sin(.17 * across + uv.x * 9));
                    float fibers = .051 * sin(across * 2.8) + .046 * sin(6.1 * across + sin(along));
                    float groove = smoothstep(.65, 1, ring) * .15;
                    float grain = .99 + .062 * ring + fibers - groove + .052 * sin(across * .26);
                    float ends = smoothstep(.01, .14, min(uv.x, 1 - uv.x));
                    color = half3(.84, .66, .42) * grain * color.b * (.67 + .33 * ends);
                }
                if (abs(input.color.a - 244.0 / 255.0) < .002)
                {
                    color = Mineral(color, input.world, input.normal);
                }
                // Outcrops use the original local rock surface in world space.
                if (input.color.a > .98)
                {
                    float3 uv = input.world * .26;
                    half3 weights = pow(abs(input.normal), 4);
                    weights /= max(.001, weights.x + weights.y + weights.z);
                    half3 stone = SAMPLE_TEXTURE2D(_Stone, sampler_Stone, uv.yz).rgb * weights.x
                        + SAMPLE_TEXTURE2D(_Stone, sampler_Stone, uv.xz).rgb * weights.y
                        + SAMPLE_TEXTURE2D(_Stone, sampler_Stone, uv.xy).rgb * weights.z;
                    color *= .32 + stone * 1.79;
                }
                #endif
                half3 fogged = lerp(MixFog(color * illumination, input.fog), color * illumination, _Pal3FogReduction);
                return half4(ApplyPal3PlaneFog(fogged, input.world, 1), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment DetailNormals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment DetailDepth
            ENDHLSL
        }
    }
}
