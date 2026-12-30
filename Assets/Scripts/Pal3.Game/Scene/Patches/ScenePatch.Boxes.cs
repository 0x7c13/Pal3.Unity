// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene
{
    using System;
    using Core.DataReader.Scn;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        internal bool RestorePushablePosition => !_scene.IsCity("m02");

        private bool IsTombWalkway => _scene.Is("m24", "3");

        internal bool AllowPartialBoxSupport => IsTombWalkway;

        // Preserve the original position guard for legacy imports.
        internal float? AlignedLane(int id, float x) =>
            IsTombWalkway && id == 13 && MathF.Abs(x - (-49.04671f)) < .01f ? -47.5f : null;

        internal Bounds BoxDeck(in ScnObjectInfo info, Vector2Int cell, Bounds bounds)
        {
            // M24/3 has two gaps beside the upper walkway. Only a box centred
            // in a gap may bridge the NAV margin. Keep the push collider below
            // and the width across the lane unchanged.
            if (!IsTombWalkway)
                return bounds;

            bool single = cell.x is >= 147 and <= 150 && cell.y is 159 or 160;
            bool pair = cell.y is >= 177 and <= 179 && cell.x is >= 119 and <= 125;
            bool alongZ = single || (!pair && info.Id == 13);

            // Fixed boxes retain their full span. Elsewhere a movable box
            // only supports its own length, even one push short of the bank.
            var size = bounds.size;
            float length = !single && !pair && info.Times != 0 ? 2.5f : size.x;
            bounds.size = alongZ ? new Vector3(size.z, size.y, length) : new Vector3(length, size.y, size.z);

            // The single box and the near half of the pair fall about half
            // a unit short of the bank. Extend only the bank-facing end.
            if (single || (pair && cell.x <= 121))
            {
                const float reach = .8f;
                Vector3 towardBank = single ? Vector3.back : Vector3.right;
                bounds.Encapsulate(bounds.center + towardBank * (length * .5f + reach));
            }

            return bounds;
        }
    }
}
#endif
