// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using UnityEngine;

    // gbengine9/physics/gbcollide.cpp:265..335. Keep its parallel-plane
    // branch too; a conventional slab test has different native edge results.
    internal static class NativeRayIntersection
    {
        internal static bool HitAabb(Ray nativeRay, Vector3 min, Vector3 max) =>
            HitAabb(nativeRay.origin, nativeRay.direction, min, max);

        internal static bool HitObb(Ray nativeRay, Vector3 size, Matrix4x4 transform)
        {
            Vector3 x = new(transform.m00, transform.m10, transform.m20);
            Vector3 y = new(transform.m01, transform.m11, transform.m21);
            Vector3 z = new(transform.m02, transform.m12, transform.m22);
            Vector3 yz = Vector3.Cross(y, z);
            Vector3 zx = Vector3.Cross(z, x);
            Vector3 xy = Vector3.Cross(x, y);
            float determinant = Vector3.Dot(x, yz);
            if (determinant == 0f || float.IsNaN(determinant) || float.IsInfinity(determinant))
                return false;
            Vector3 relative = nativeRay.origin - new Vector3(transform.m03, transform.m13, transform.m23);
            Vector3 origin = new(Vector3.Dot(relative, yz), Vector3.Dot(relative, zx), Vector3.Dot(relative, xy));
            Vector3 direction = new(Vector3.Dot(nativeRay.direction, yz), Vector3.Dot(nativeRay.direction, zx),
                Vector3.Dot(nativeRay.direction, xy));
            origin /= determinant;
            direction /= determinant;
            // Do not construct a Ray here: its direction normalization would
            // alter the native epsilon after an inverse nonuniform scale.
            return HitAabb(origin, direction, -size * .5f, size * .5f);
        }

        private static bool HitAabb(Vector3 origin, Vector3 direction, Vector3 min, Vector3 max)
        {
            bool parallelX = Math.Abs(direction.x) < .000001f;
            bool parallelY = Math.Abs(direction.y) < .000001f;
            bool parallelZ = Math.Abs(direction.z) < .000001f;
            if (parallelX || parallelY || parallelZ)
            {
                if (!parallelX)
                    return origin.y >= min.y && origin.y <= max.y && origin.z >= min.z && origin.z <= max.z;
                if (!parallelY)
                    return origin.x >= min.x && origin.x <= max.x && origin.z >= min.z && origin.z <= max.z;
                return origin.y >= min.y && origin.y <= max.y && origin.x >= min.x && origin.x <= max.x;
            }
            float x0 = (min.x - origin.x) / direction.x;
            float x1 = (max.x - origin.x) / direction.x;
            float y0 = (min.y - origin.y) / direction.y;
            float y1 = (max.y - origin.y) / direction.y;
            float z0 = (min.z - origin.z) / direction.z;
            float z1 = (max.z - origin.z) / direction.z;
            float nearest = Math.Max(Math.Min(x0, x1), Math.Max(Math.Min(y0, y1), Math.Min(z0, z1)));
            float farthest = Math.Min(Math.Max(x0, x1), Math.Min(Math.Max(y0, y1), Math.Max(z0, z1)));
            return farthest >= 0f && nearest <= farthest;
        }
    }
}
