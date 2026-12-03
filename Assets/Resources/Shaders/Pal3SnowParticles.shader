// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/SnowParticles"
{
    Properties
    {
        _MainTex ("Original snow texture", 2D) = "black" {}
    }
    SubShader
    {
        // Keep snow before the existing rain queue. This is URP weather
        // routing, not a claim of exact original billboard-stage ordering.
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+90" "RenderType" = "Transparent" }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One One
            ZWrite Off
            // p_add.gbf enables depth; LEqual is the declared URP-compatible
            // comparison, not a reconstruction of inherited D3D ZFunc state.
            ZTest LEqual
            Cull Off
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);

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
                half3 color : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                output.color = input.color.rgb;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 snow = SAMPLE_TEXTURE2D(_MainTex, sampler_LinearClamp, input.uv).rgb * input.color;
                // Add only the original texture's RGB; never replace the
                // scene alpha with the snow texture's opaque black border.
                return half4(snow, 0.0h);
            }
            ENDHLSL
        }
    }
}
