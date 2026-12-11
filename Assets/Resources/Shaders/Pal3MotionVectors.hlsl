// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"

CBUFFER_START(UnityPerMaterial)
    float _GbNativeLighting;
    float4 _GbMaterialDiffuse;
    float4 _GbMaterialAmbient;
    float4 _MainTex_ST;
    #if defined(PAL3_MOTION_CUTOUT)
        float _Threshold;
        float _HasShadowTex;
        float4 _ShadowTex_ST;
        float _LightmapScale;
        float4 _TintColor;
        float _BattleSelection;
    #else
        float4 _TintColor;
        float _BattleSelection;
        float _HasShadowTex;
        float4 _ShadowTex_ST;
        float _LightmapScale;
    #endif
CBUFFER_END

#include "GameBoxNativeLighting.hlsl"

TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_ShadowTex);
SAMPLER(sampler_ShadowTex);

struct MotionAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 color : COLOR;
    float2 uv : TEXCOORD0;
    float2 lightmapUV : TEXCOORD1;
    float4 previousOS : TEXCOORD4;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct MotionVaryings
{
    float4 positionCS : SV_POSITION;
    float4 currentCS : TEXCOORD0;
    float4 previousCS : TEXCOORD1;
    float2 uv : TEXCOORD2;
    float2 lightmapUV : TEXCOORD3;
    float4 color : TEXCOORD4;
    UNITY_VERTEX_OUTPUT_STEREO
};

MotionVaryings MotionVertex(MotionAttributes input)
{
    MotionVaryings output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
    output.currentCS = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.positionOS));
    float4 previousOS = input.previousOS.w > 1.5 ? float4(input.previousOS.xyz, 1) : input.positionOS;
    output.previousCS = mul(_PrevViewProjMatrix, mul(UNITY_PREV_MATRIX_M, previousOS));
    output.uv = TRANSFORM_TEX(input.uv, _MainTex);
    output.lightmapUV = TRANSFORM_TEX(input.lightmapUV, _ShadowTex);
    output.color = GameBoxVertexColor(input.positionOS.xyz, input.normalOS, input.color);
    return output;
}

half4 MotionFragment(MotionVaryings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    #if defined(PAL3_MOTION_CUTOUT)
        half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
        if (_GbNativeLighting > 0.5)
        {
            half4 lightmap = _HasShadowTex > 0.5 ? SAMPLE_TEXTURE2D(_ShadowTex, sampler_ShadowTex, input.lightmapUV) : 1;
            color = GameBoxTextureStages(color, lightmap, input.color, _HasShadowTex);
        }
        else if (_GbVertexColor > 0.5)
        {
            color *= input.color;
        }
        clip(color.a - _Threshold);
    #endif
    return half4(CalcNdcMotionVectorFromCsPositions(input.currentCS, input.previousCS), 0, 0);
}
