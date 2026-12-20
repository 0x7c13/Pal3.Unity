// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#ifndef PAL3_PLANE_FOG_INCLUDED
#define PAL3_PLANE_FOG_INCLUDED

float4 _Pal3PlaneFog;
float4 _Pal3PlaneFogColor;
float _Pal3PlaneFogReceiver;

half3 ApplyPal3PlaneFog(half3 color, float3 positionWS, float receiver)
{
    // ScenePlaneFog supplies the complete plane divided by the native end distance.
    float amount = saturate(dot(float4(positionWS, 1.0), _Pal3PlaneFog));
    return lerp(color, _Pal3PlaneFogColor.rgb, amount * receiver);
}

half3 ApplyPal3PlaneFog(half3 color, float3 positionWS)
{
    return ApplyPal3PlaneFog(color, positionWS, _Pal3PlaneFogReceiver);
}

#endif
