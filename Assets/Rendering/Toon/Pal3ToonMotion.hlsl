// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#include "Pal3ToonInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"

struct ToonMotionVaryings
{
    float4 positionCS : SV_POSITION;
    float4 currentCS : TEXCOORD0;
    float4 previousCS : TEXCOORD1;
    float2 uv : TEXCOORD2;
    float2 lightmapUV : TEXCOORD3;
    float4 color : TEXCOORD4;
    UNITY_VERTEX_OUTPUT_STEREO
};

ToonMotionVaryings ToonMotionVertex(ToonAttributes input)
{
    ToonMotionVaryings output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
    output.currentCS = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.positionOS));
    float4 previousOS = input.previousPositionOS.w > 1.5 ? float4(input.previousPositionOS.xyz, 1) : input.positionOS;
    output.previousCS = mul(_PrevViewProjMatrix, mul(UNITY_PREV_MATRIX_M, previousOS));
    output.uv = TRANSFORM_TEX(input.uv, _MainTex);
    output.lightmapUV = TRANSFORM_TEX(input.lightmapUV, _ShadowTex);
    output.color = ToonVertexColor(input.color);
    return output;
}

half4 ToonMotionFragment(ToonMotionVaryings input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    #if defined(PAL3_TOON_CUTOUT)
        half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
        half alpha = color.a * input.color.a;
        if (_UnlitBackground > 0.5)
        {
            half4 lightmap = _HasShadowTex > 0.5 ? SAMPLE_TEXTURE2D(_ShadowTex, sampler_ShadowTex, input.lightmapUV) : 1.0;
            alpha = ToonPaintedTextureStages(color, lightmap, input.color).a;
        }
        clip(alpha - _Threshold);
    #endif
    return half4(CalcNdcMotionVectorFromCsPositions(input.currentCS, input.previousCS), 0, 0);
}
