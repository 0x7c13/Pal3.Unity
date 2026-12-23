// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

float WaterHash(float2 v)
{
    float3 p = frac(v.xyx * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float NoiseWater(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(
        lerp(WaterHash(i), WaterHash(i + float2(1.0, 0.0)), f.x),
        lerp(WaterHash(i + float2(0.0, 1.0)), WaterHash(i + 1.0), f.x),
        f.y);
}

half3 WaterBodyColor(half3 pigment, float depth)
{
    half3 shallows = pigment * half3(0.86, 1.1, 0.99) + half3(0.072, 0.095, 0.048);
    half3 depths = pigment * half3(0.43, 0.69, 0.84) + half3(0.014, 0.018, 0.049);
    return lerp(shallows, depths, saturate(depth));
}
