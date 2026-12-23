// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/Effect"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("Depth test", Float) = 4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
        _AlphaMode ("Original alpha operation", Float) = 0
        _StrokeWeight ("Stroke weight", Float) = 1
        _ScreenWeight ("Screen blend weight", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
        }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend [_SrcBlend] [_DstBlend]
            ZTest [_ZTest]
            ZWrite Off
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float _AlphaMode;
                float _ScreenWeight;
                float _StrokeWeight;
                float _SrcBlend;
                float _DstBlend;
            CBUFFER_END
            Varyings Vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS);
                o.uv = i.uv;
                o.color = i.color;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half4 col = tex * i.color;
                if (_AlphaMode > 1.5)
                {
                    col.a = tex.a;
                }
                else if (_AlphaMode > 0.5)
                {
                    col.a = saturate(tex.a + i.color.a);
                }
                // Screen uses premultiplied light. Original ONE/ONE particles
                // carry their intensity in RGB, while geometry uses SRC_ALPHA.
                if (_ScreenWeight > 0)
                {
                    half opacity = _AlphaMode > 0.5 ? 1.0h : col.a;
                    col.rgb = saturate(col.rgb * (opacity * _ScreenWeight));
                }
                // ONE_MINUS_SRC_ALPHA must also release the background.
                // For straight alpha the source factor already includes col.a.
                if (_DstBlend == 10.0)
                {
                    col.a *= _StrokeWeight;
                    if (_SrcBlend == 1.0)
                        col.rgb *= _StrokeWeight;
                }
                else if (_DstBlend != 0.0)
                {
                    col.rgb *= _StrokeWeight;
                }
                return col;
            }
            ENDHLSL
        }
    }
}
