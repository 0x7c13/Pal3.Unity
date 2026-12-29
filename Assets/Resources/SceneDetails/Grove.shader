// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/Scene Grove"
{
    Properties
    {
        _Sprays ("Leaf clusters", 2D) = "white" {}
        _Sprigs ("Botanical atlas", 2D) = "white" {}
        [NoScaleOffset] _Bark ("Trunk grain", 2D) = "gray" {}
        _Accent ("Flowers and berries", Color) = (1,1,1,1)
        [HideInInspector] _TipEye ("Tip eye", Vector) = (0,0,0,0)
        [HideInInspector] _TipRange ("Tip fade range", Vector) = (26,48,0,0)
        _LeafShade ("Leaf shade", Range(0, 1)) = 0
        [HideInInspector] _ArtKind ("Surface type", Float) = -1
        [NoScaleOffset] _ArtAtlas ("Surface atlas", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" "RenderType" = "TransparentCutout" }
        Cull Off
        HLSLINCLUDE
        #pragma multi_compile_local _ PAL3_CANOPY
        #pragma multi_compile_local_vertex _ PAL3_TIPS
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Assets/Resources/Shaders/Pal3PlaneFog.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_Sprays);
        SAMPLER(sampler_Sprays);
        TEXTURE2D(_Sprigs);
        SAMPLER(sampler_Sprigs);
        TEXTURE2D(_Bark);
        SAMPLER(sampler_Bark);
        CBUFFER_START(UnityPerMaterial)
            half4 _Accent;
            half _LeafShade;
            float _ArtKind;
            float4 _TipEye;
            float4 _TipRange;
        CBUFFER_END

        struct Attributes
        {
            float3 vertex : POSITION;
            half4 color : COLOR;
            half3 normal : NORMAL;
            float3 uv : TEXCOORD0;
            #if defined(PAL3_TIPS)
                float4 anchor : TEXCOORD1;
            #endif
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            half4 color : COLOR;
            float3 uv : TEXCOORD0;
            float3 world : TEXCOORD1;
            half3 normal : TEXCOORD2;
            half fog : TEXCOORD3;
            #if defined(PAL3_SURFACE_ART)
                half windWeight : TEXCOORD4;
            #endif
        };

        half Leaves(Varyings i);
        #define PAL3_DETAIL_LEAVES
        #include "DetailLighting.hlsl"

        Varyings Vert(Attributes v)
        {
            UNITY_SETUP_INSTANCE_ID(v);
            Varyings o;
            #if defined(PAL3_TIPS)
                float dist = distance(v.anchor.xyz, _TipEye.xyz) * _TipEye.w;
                float fade = smoothstep(_TipRange.x, _TipRange.y, dist);
                v.vertex = lerp(v.vertex, v.anchor.xyz, fade);
                v.color.a = lerp(v.color.a, v.anchor.w, fade);
            #endif
            float3 p = TransformObjectToWorld(v.vertex);
            float t = DetailWindTime();
            #if defined(PAL3_CANOPY)
                float wave = dot(p.xz, float2(.756, .463)) - t * 1.98;
                float breeze = sin(wave + p.y * .19) + .26 * sin(wave * 1.71 + p.z * .42);
                float flutter = sin(dot(p, float3(2.1, .95, -1.27)) - t * 3.76);
                p.xz += (float2(.095, .054) * breeze + float2(.012, -.022) * flutter) * v.color.a;
                p.y += .024 * flutter * v.color.a * v.color.a;
            #else
                float wave = dot(p.xz, float2(.65, .51)) + t * 1.5;
                p.xz += float2(.12, .052) * sin(wave) * v.color.a * v.uv.y;
            #endif
            o.world = p;
            o.normal = TransformObjectToWorldNormal(v.normal);
            o.positionCS = TransformWorldToHClip(p);
            o.uv = v.uv;
            o.color = v.color;
            #if defined(PAL3_SURFACE_ART)
                o.windWeight = v.color.a;
            #endif
            #if defined(PAL3_CANOPY)
                // Wind weights distinguish foliage from bark. Shade the lower tiers
                // and the inner folds, leaving the exposed tips in sunlight.
                half shade = _LeafShade * saturate(v.color.a * 4);
                half height = saturate(v.color.g * 3.2 - 1.75);
                o.color.rgb *= 1 - shade * (.54 - .37 * height - .12 * v.color.a);
                if (v.uv.z > .5)
                {
                    o.color.rgb = v.color.rgb * (1 - _LeafShade * (.47 - .48 * v.color.a));
                }
                o.color.a = .38 * shade;
            #endif
            o.fog = ComputeFogFactor(o.positionCS.z);
            return o;
        }

        half4 SampleBranch(float3 uv)
        {
            UNITY_BRANCH
            if (uv.z > 1.5)
            {
                return half4(0, .8, 0, 1);
            }
            UNITY_BRANCH
            if (uv.z > .5)
            {
                half4 blade = SAMPLE_TEXTURE2D(_Sprigs, sampler_Sprigs, uv.xy);
                clip(blade.a - .38);
                return blade;
            }
            half4 original = SAMPLE_TEXTURE2D(_Sprays, sampler_Sprays, uv.xy);
            clip(original.a - .4);
            return original;
        }

        half Leaves(Varyings i)
        {
            #if defined(PAL3_CANOPY)
                return SampleBranch(i.uv).a;
            #else
                half mask = SAMPLE_TEXTURE2D(_Sprays, sampler_Sprays, i.uv.xy).r;
                clip(mask + .5 - .76 * i.color.a);
                return mask;
            #endif
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode" = "UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma multi_compile_local _ PAL3_SURFACE_ART
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #if defined(PAL3_SURFACE_ART)
                #define PAL3_ART_KIND_IN_CBUFFER
                #include "SurfaceArt.hlsl"
            #endif

            half4 Frag(Varyings i) : SV_Target
            {
                #if defined(PAL3_CANOPY)
                    half4 texel = SampleBranch(i.uv);
                    half3 pigment;
                    UNITY_BRANCH
                    if (i.uv.z > 2.5)
                    {
                        // The opaque trunk uses the bark half of the timber atlas.
                        half3 wood = SAMPLE_TEXTURE2D(_Bark, sampler_Bark, i.uv.xy).rgb;
                        half value = dot(wood, half3(.27, .64, .09));
                        pigment = lerp(wood, value.xxx, .42) * i.color.rgb;
                    }
                    else if (i.uv.z > .5)
                    {
                        half3 leafTone = i.color.rgb;
                        half value = dot(leafTone, half3(.26, .63, .11));
                        leafTone = lerp(leafTone, value.xxx, .125);
                        half3 foliage = lerp(leafTone, _Accent.rgb, texel.r);
                        half3 tint = lerp(half3(.82, .94, 1.04), half3(1.12, 1.05, .9), texel.g);
                        pigment = lerp(foliage * tint, half3(.195, .164, .078), texel.b) * (.22 + texel.g * .94);
                    }
                    else
                    {
                        half gray = dot(texel.rgb, half3(.2126, .7152, .0722));
                        pigment = lerp(texel.rgb, gray.xxx, i.color.a) * i.color.rgb * 1.22;
                        half leaf = saturate(i.color.a * 9);
                        float fiber = i.uv.x * 528 + sin(i.uv.y * 15 + i.uv.x * 83) * 3;
                        half grain = sin(fiber) * .062 + .031 * sin(2.7 * fiber);
                        grain *= 1 - smoothstep(1.4, 3.14, fwidth(fiber));
                        // The timber atlas has its own grain and annual rings. Weather it in
                        // world space to avoid stretching the lichen along long log UVs.
                        if (_LeafShade == 0)
                        {
                            float2 q = float2(i.world.x + .35 * i.world.z, i.world.z + i.world.y * .88);
                            half3 fleck = SAMPLE_TEXTURE2D(_Sprays, sampler_Sprays, float2(q.x * .32, .02 + .46 * frac(q.y * .39))).rgb;
                            half moss = smoothstep(.005, .055, fleck.g - fleck.r) * saturate((.51 - i.uv.y) * 30);
                            pigment *= .73 + fleck * .56;
                            pigment = lerp(pigment, half3(.31, .364, .147) * (.66 + fleck.g), moss * .79);
                            grain = 0;
                        }
                        pigment *= lerp(half3(.94, .92, .89) + grain, half3(1.08, .99, .91), leaf);
                    }
                #else
                    half mask = Leaves(i);
                #endif
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half diffuse = abs(dot(normalize(i.normal), sun.direction));
                half3 lit = DetailAmbient(half3(.55, .61, .71)) + sun.color * sun.shadowAttenuation * (.29 + .33 * diffuse);
                #if !defined(PAL3_CANOPY)
                    float x = i.uv.x * 75 + 2 * sin(i.uv.y * 2 + i.uv.x * 12) + sin(i.uv.y * 3);
                    half bark = .92 + .14 * sin(x) + .09 * sin(2.6 * x) + .06 * sin(7 * x);
                    half3 pigment = i.color.rgb * lerp(bark, .55 + mask * .94, i.color.a);
                #endif
                half3 color = pigment * lit;
                #if defined(PAL3_SURFACE_ART)
                    // A single draw can contain original cards (wind), new sprays
                    // (UV.z = 1), rigid supports (UV.z = 2) and textured trunks (UV.z = 3).
                    bool foliage = i.windWeight > 0 || (i.uv.z > .5 && i.uv.z < 1.5);
                    float kind = _ArtKind;
                    if (kind == 10 || kind == 11)
                    {
                        kind = foliage ? 10 : (kind == 11 ? 11 : 7);
                    }
                    color = ApplySurfaceArt(color, i.world, i.normal, i.uv.xy, sun.shadowAttenuation, kind);
                #endif
                half3 fogged = lerp(MixFog(color, i.fog), color, _Pal3FogReduction);
                return half4(ApplyPal3PlaneFog(fogged, i.world, 1), 1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma multi_compile_instancing
            #pragma vertex Shadow
            #pragma fragment Cast
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            float3 _LightDirection;
            float3 _LightPosition;

            Varyings Shadow(Attributes v)
            {
                Varyings o = Vert(v);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDir = SafeNormalize(_LightPosition - o.world);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                float3 n = dot(o.normal, lightDir) < 0 ? -o.normal : o.normal;
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(o.world, n, lightDir));
                o.positionCS = ApplyShadowClamping(o.positionCS);
                return o;
            }

            half4 Cast(Varyings i) : SV_Target
            {
                Leaves(i);
                return 0;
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
            #pragma multi_compile_instancing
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
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
