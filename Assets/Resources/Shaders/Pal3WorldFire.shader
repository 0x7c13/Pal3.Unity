// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

Shader "Pal3/WorldFire"
{
    Properties
    {
        _MainTex ("Original MXFire frame", 2D) = "black" {}
        _Tint ("Original diffuse RGBA", Color) = (1, 1, 1, 1)
        _DrawEnabled ("Current Game-camera admission", Float) = 0
    }
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "DisableBatching" = "True"
        }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha One
            Cull Off
            ZWrite Off
            // Explicit modern depth policy; native GBF leaves ZTest inherited.
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                float _DrawEnabled;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                // FireEffect already placed this root at the original local
                // anchor. Only that center follows the object/view transform;
                // the full quad and flare bottom offset remain in view XY.
                float3 centerWS = TransformObjectToWorld(float3(0, 0, 0));
                float3 positionVS = TransformWorldToView(centerWS);
                positionVS.xy += input.positionOS.xy;
                output.positionCS = mul(UNITY_MATRIX_P, float4(positionVS, 1));
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                clip(_DrawEnabled - .5);
                // Retain original DDS alpha, including DXT3 coverage. No forced
                // opaque alpha and no premultiply before SrcAlpha/One blending.
                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Tint;
            }
            ENDHLSL
        }
    }
}
