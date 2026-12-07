// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#ifndef PAL3_PLANE_FOG_INCLUDED
#define PAL3_PLANE_FOG_INCLUDED

float4 _Pal3PlaneFog;
float4 _Pal3PlaneFogColor;
float _Pal3PlaneFogActor;

half3 ApplyPal3PlaneFog(half3 color, float3 positionWS)
{
    // Native gbStaticMesh normalizes (0, 1, 0, height) by the fixed 100 GB end distance.
    float amount = saturate((positionWS.y + _Pal3PlaneFog.x) * _Pal3PlaneFog.y);
    return lerp(color, _Pal3PlaneFogColor.rgb, amount * _Pal3PlaneFog.z * _Pal3PlaneFogActor);
}

#endif
