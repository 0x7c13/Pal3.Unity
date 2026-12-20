// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3WaterReflectionProxy"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _ShadowTex ("Lightmap", 2D) = "white" {}
        _TintColor ("Tint", Color) = (1, 1, 1, 1)
        _HasShadowTex ("Baked", Float) = 0
        _LightmapScale ("Scale", Float) = 1
        _Cut ("Clip", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Cull Off

        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4x4 _Pal3WaterProxyVP;
            float _Pal3WaterProxyPlaneY;
            float _Pal3WaterProxyInvRange;

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_ShadowTex);
            SAMPLER(sampler_ShadowTex);
            #if defined(PAL3_PROXY_ARRAY)
                TEXTURE2D_ARRAY(_ProxyMaps);
                SAMPLER(sampler_ProxyMaps);
            #endif

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _ShadowTex_ST;
                half4 _TintColor;
                half _HasShadowTex;
                half _LightmapScale;
                half _Cut;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float3 lightmapUV : TEXCOORD1;
                #if defined(PAL3_PROXY_VERTEX_COLOR)
                    half4 color : COLOR;
                #endif
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 uv : TEXCOORD0;
                float height : TEXCOORD1;
                float relativeDepth : TEXCOORD2;
                #if defined(PAL3_PROXY_ARRAY)
                    nointerpolation float slice : TEXCOORD3;
                #elif defined(PAL3_PROXY_VERTEX_COLOR)
                    half4 color : TEXCOORD3;
                #endif
            };

            Varyings ProxyVertex(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = mul(_Pal3WaterProxyVP, float4(positionWS, 1.0));
                output.uv = float4(
                    TRANSFORM_TEX(input.uv, _MainTex),
                    TRANSFORM_TEX(input.lightmapUV.xy, _ShadowTex));
                #if defined(PAL3_PROXY_ARRAY)
                    output.slice = input.lightmapUV.z;
                #elif defined(PAL3_PROXY_VERTEX_COLOR)
                    output.color = input.color;
                #endif
                output.height = positionWS.y - _Pal3WaterProxyPlaneY;
                output.relativeDepth = output.positionCS.w * _Pal3WaterProxyInvRange;
                return output;
            }

            half4 SampleProxy(Varyings input)
            {
                clip(input.height);
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv.xy);
                #if defined(PAL3_PROXY_VERTEX_COLOR)
                    color *= input.color;
                #endif
                UNITY_BRANCH
                if (_Cut > 0.001)
                {
                    clip(color.a - _Cut);
                }
                return color;
            }

            half4 ProxyDepth(Varyings input) : SV_Target
            {
                SampleProxy(input);
                return 0;
            }

            half4 ProxyFragment(Varyings input) : SV_Target
            {
                half4 color = SampleProxy(input);
                half3 light = 1.0;
                UNITY_BRANCH
                if (_HasShadowTex > 0.5)
                {
                    #if defined(PAL3_PROXY_ARRAY)
                        light = SAMPLE_TEXTURE2D_ARRAY(_ProxyMaps, sampler_ProxyMaps, input.uv.zw, input.slice).rgb * _LightmapScale;
                    #else
                        light = SAMPLE_TEXTURE2D(_ShadowTex, sampler_ShadowTex, input.uv.zw).rgb * _LightmapScale;
                    #endif
                }
                half visibility = 1.0 - smoothstep(0.78, 1.0, input.relativeDepth);
                half coverage = visibility * saturate(_TintColor.a);
                return half4(color.rgb * _TintColor.rgb * light * coverage, coverage);
            }
        ENDHLSL

        Pass
        {
            Name "Opaque"
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ PAL3_PROXY_ARRAY PAL3_PROXY_VERTEX_COLOR
            #pragma require 2darray : PAL3_PROXY_ARRAY
            #pragma vertex ProxyVertex
            #pragma fragment ProxyFragment
            ENDHLSL
        }

        // Only fading characters need the nearest visible layer of their two-sided meshes.
        Pass
        {
            Name "FadeDepth"
            ColorMask 0
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ PAL3_PROXY_VERTEX_COLOR
            #pragma vertex ProxyVertex
            #pragma fragment ProxyDepth
            ENDHLSL
        }

        Pass
        {
            Name "FadeColor"
            ZWrite Off
            ZTest Equal
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.0
            #pragma multi_compile_local _ PAL3_PROXY_VERTEX_COLOR
            #pragma vertex ProxyVertex
            #pragma fragment ProxyFragment
            ENDHLSL
        }
    }
}
