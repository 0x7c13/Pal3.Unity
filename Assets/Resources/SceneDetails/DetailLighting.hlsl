// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

// Shared by the foliage and tree passes. Keep the same wind displacement and leaf cutout in depth.
float4 _Pal3ToonSceneLighting;
float _Pal3FogReduction;

float DetailWindTime()
{
    // Gameplay and its snapshots share the pausable clock. Previews use Unity time.
    return _Pal3ToonSceneLighting.w > 0.0 ? _Pal3ToonSceneLighting.w : _Time.y;
}

half3 DetailAmbient(half3 day)
{
    return lerp(day, half3(.25, .29, .42), _Pal3ToonSceneLighting.x);
}

half4 DetailDepth(Varyings input) : SV_Target
{
    #if defined(PAL3_DETAIL_LEAVES)
        Leaves(input);
    #endif
    return input.positionCS.zzzz;
}

half4 DetailNormals(Varyings input) : SV_Target
{
    #if defined(PAL3_DETAIL_LEAVES)
        Leaves(input);
    #endif
    float3 normalWS = SafeNormalize(input.normal);
    #if defined(_GBUFFER_NORMALS_OCT)
        float2 oct = saturate(PackNormalOctQuadEncode(normalWS) * .5 + .5);
        return half4(PackFloat2To888(oct), 0);
    #else
        return half4(normalWS, 0);
    #endif
}
