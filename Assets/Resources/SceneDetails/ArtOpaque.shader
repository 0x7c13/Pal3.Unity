// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Hidden/Pal3/ArtOpaque"
{
    Properties
    {
        [HideInInspector] _Threshold ("Alpha Cutoff", Float) = 1
        [HideInInspector] _ReceiveLighting ("Receive Lighting", Float) = 1
        [HideInInspector] _ArtKind ("Surface type", Float) = -1
        [NoScaleOffset] _ArtAtlas ("Surface atlas", 2DArray) = "" {}
        [HideInInspector] _SnowField ("Snow", 2D) = "black" {}
        [HideInInspector] _SnowOrigin ("Snow origin", Vector) = (0,0,0,0)
        [HideInInspector] _Powder ("Powder", 2D) = "gray" {}
        [HideInInspector] _SnowTracks ("Footprints", 2D) = "black" {}
        [HideInInspector] _TrackRegion ("Footprint region", Vector) = (0,0,0,0)
        [HideInInspector] _TrackWindow ("Track window", Vector) = (0,0,0,0)
        _MainTex ("Texture", 2D) = "white" {}
        [HideInInspector] _BattleSelection ("Battle selection luminance", Float) = -1
        _TintColor ("Tint Color", Color) = (1, 1, 1, 1)
        _ShadowTex ("Baked Shadow", 2D) = "white" {}
        _HasShadowTex ("Has Baked Shadow", Float) = 0
        _LightmapScale ("Baked Light Scale", Float) = 1.666667
        _ReceiveShadows ("Receive Shadows", Float) = 1
        [HideInInspector] _IsCharacter ("Character", Float) = 0
        [HideInInspector] _UnlitBackground ("Painted background", Float) = 0
        [HideInInspector] _BackgroundBrightness ("Background brightness", Float) = 1
        [HideInInspector] _SourceDiffuseAlpha ("Original POL diffuse alpha", Float) = 1
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #define PAL3_TOON_MATERIAL_FIELDS float _ArtKind; float4 _SnowOrigin; float4 _SnowField_TexelSize; float4 _TrackWindow; float4 _TrackRegion;
        ENDHLSL

        Pass
        {
            Name "ToonForward"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma multi_compile_local_fragment _ PAL3_SNOW
            #pragma vertex ArtVertex
            #pragma fragment ArtFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #define PAL3_DEFER_TOON_FOG
            #include "Assets/Rendering/Toon/Pal3ToonForward.hlsl"
            #if defined(PAL3_SNOW)
                #include "Snow.hlsl"
            #endif
            #define PAL3_ART_KIND_IN_CBUFFER
            #include "SurfaceArt.hlsl"

            ToonVaryings ArtVertex(ToonAttributes input, float3 trim : TEXCOORD2, out half2 blend : TEXCOORD6)
            {
                blend = trim.z == 3 ? trim.xy : 0;
                return ToonVertex(input);
            }

            half4 ArtFragment(ToonVaryings input, half2 blend : TEXCOORD6) : SV_Target
            {
                ToonSurface surface;
                half4 color = ToonFragmentWithSurface(input, surface);
                if (_ArtKind >= 0 && _UnlitBackground <= .5 && _BattleSelection < 0)
                {
                    color.rgb = ArtGround(color.rgb, input.positionWS, input.normalWS, blend);
                    color.rgb = ApplySurfaceArt(color.rgb, input.positionWS, input.normalWS, input.uv, surface.shadowAttenuation);
                }
                #if defined(PAL3_SNOW)
                    ApplySnow(color.rgb, input.positionWS, SafeNormalize(input.normalWS), surface.shadowAttenuation);
                #endif
                color.rgb = lerp(MixFog(color.rgb, input.fogFactor), color.rgb, _Pal3FogReduction);
                color.rgb = ApplyPal3PlaneFog(color.rgb, input.positionWS);
                return color;
            }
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
            #pragma vertex ToonDepthVertex
            #pragma fragment ToonDepthFragment
            #include "Assets/Rendering/Toon/Pal3ToonDepth.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ToonDepthVertex
            #pragma fragment ToonDepthFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #define PAL3_TOON_DEPTH_NORMALS
            #include "Assets/Rendering/Toon/Pal3ToonDepth.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ToonShadowVertex
            #pragma fragment ToonShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Assets/Rendering/Toon/Pal3ToonShadow.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "MotionVectors"
            Tags { "LightMode" = "MotionVectors" }
            ColorMask RG
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ToonMotionVertex
            #pragma fragment ToonMotionFragment

            #include "Assets/Rendering/Toon/Pal3ToonMotion.hlsl"
            ENDHLSL
        }

    }
}
