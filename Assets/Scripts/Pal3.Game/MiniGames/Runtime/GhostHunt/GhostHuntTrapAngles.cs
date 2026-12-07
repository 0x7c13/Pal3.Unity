// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using UnityEngine;

    // PAL3A 515C4C/431ED2 arithmetic and explicit float-store contract. Math's
    // platform CRT and A's unavailable engine Normalize remain separate boundaries.
    internal static class GhostHuntTrapAngles
    {
        private const float Units = 20f;
        private const float NativePi = 3.1415927410125732f;
        private const float DegreesToRadians = 0.01745329238474369f;
        private const float RadiansToDegrees = 57.295780181884766f;

        // Both arguments are Unity world positions. The caller must supply a NAV
        // tile center for the cursor and skip the original anchor-rect interior.
        // Coincident points intentionally propagate the original NaN boundary.
        internal static float EditingYaw(Vector3 fromUnity, Vector3 cursorTileCenterUnity)
        {
            float fromX = -fromUnity.x * Units;
            float fromZ = fromUnity.z * Units;
            float toX = -cursorTileCenterUnity.x * Units;
            float toZ = cursorTileCenterUnity.z * Units;
            double dx = (double)fromX - toX;
            double dz = (double)fromZ - toZ;
            double angle = Math.Atan(-dx / dz);
            if (fromZ > toZ)
                angle += NativePi;
            else if (fromZ == toZ)
                angle = -angle;
            return (float)(-angle * RadiansToDegrees);
        }

        // Returns the pre-Normalize Unity direction. Native callers pass
        // (-Info.rotate, Info.rotateX, Info.rotateZ) and then Normalize exactly once.
        // Do not wrap yaw, flatten Y, or normalize inside this method.
        internal static Vector3 RawDirection(float yaw, float xRotation, float zRotation = 0f)
        {
            // 431F1A/22/2A explicitly spill each angle in radians to float.
            float a = (float)(-(double)yaw * DegreesToRadians);
            float b = (float)((double)xRotation * DegreesToRadians);
            float c = (float)((double)zRotation * DegreesToRadians);
            float cosA = (float)Math.Cos(a);
            float cosB = (float)Math.Cos(b);
            float cosC = (float)Math.Cos(c);
            float sinA = (float)Math.Sin(a);
            float sinB = (float)Math.Sin(b);
            // The last sin result has no preceding float spill in 431F84.
            double sinC = Math.Sin(c);
            float nativeX = (float)(-sinC * cosA - (double)sinB * sinA * cosC);
            float nativeY = (float)((double)cosC * cosB);
            float nativeZ = (float)(-sinC * sinA + (double)sinB * cosC * cosA);
            // A direction is dimensionless: reflect X, but do not divide by20.
            return new Vector3(-nativeX, nativeY, nativeZ);
        }
    }
}
#endif
