// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using UnityEngine;

    internal sealed class StoneDeck
    {
        internal readonly float Pitch;
        internal readonly float Apothem;
        internal readonly float LinkHalfWidth;
        internal readonly float LinkEnd;

        internal StoneDeck(float pitch, float apothem, float linkHalfWidth, float linkEnd)
        {
            Pitch = pitch;
            Apothem = apothem;
            LinkHalfWidth = linkHalfWidth;
            LinkEnd = linkEnd;
        }
    }

    internal readonly partial struct ScenePatch
    {
#if PAL3
        // Only the narrow central link extends across the gaps to the banks.
        private static readonly StoneDeck TowerStones = new(3.603f, 1.51f, .49f, 9.8f);

        private bool IsFourthTowerFloor => _scene.Is("m17", "7");

        internal bool HasTowerLifts => IsFourthTowerFloor;

        // Scripted reactivation would move an already correctly placed lift.
        internal bool SkipLiftActivation => _scene.Is("m22", "4");

        internal Bounds LiftBounds(int id, Bounds bounds)
        {
            // Cover the bank margin along the span only. On the diagonal
            // Penglai bridge two margin cells meet at the negative X end.
            if (_scene.Is("m06", "3") && id == 10)
            {
                bounds.center += Vector3.left * .6f;
                bounds.size += Vector3.right * 1.2f;
            }
            else if (_scene.Is("m19", "2"))
                bounds.size += Vector3.right * .6f;
            else if (_scene.Is("m24", "3") && id == 18)
                bounds.size += Vector3.forward * 1.2f;
            return bounds;
        }

        internal bool AllowBankCrossing => _scene.Is("m17", "3");

        internal (Bounds Bounds, float HeightOffset) SwordBridgeBounds(string name, Bounds bounds)
        {
            float heightOffset = 0f;

            if (_scene.IsCity("m11") &&
                name.Equals("_t.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.4f, -7.5f),
                    size = new Vector3(6f, 1f, 14.5f),
                };
            }
            else if (_scene.IsCity("m15") &&
                     name.Equals("_g.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, 0.5f, -0f),
                    size = new Vector3(4.5f, 2.8f, 19f),
                };
                heightOffset = -1.7f;
            }
            return (bounds, heightOffset);
        }

        internal Bounds PedalBounds(string name, Bounds bounds)
        {
            if (_scene.IsCity("m11") &&
                name.Equals("_h1.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.2f, 0f),
                    size = new Vector3(3f, 0.5f, 3f),
                };
            }
            else if ((_scene.Is("m15", "2") || _scene.Is("m15", "3")) &&
                name.Equals("_c.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.2f, -0.5f),
                    size = new Vector3(3.5f, 0.5f, 6f),
                };
            }
            return bounds;
        }

        internal (Bounds Bounds, StoneDeck Stones) RotatingBridgeBounds(string name, Bounds bounds)
        {
            bool towerStones = AllowBankCrossing &&
                name.Equals("_d.pol", StringComparison.OrdinalIgnoreCase);
            if (towerStones)
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.5f, 0f),
                    size = new Vector3(3.5f, 1.2f, 19.6f),
                };
            }
            else if (_scene.IsCity("m19") &&
                     name.Equals("_a.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.4f, 0f),
                    size = new Vector3(3.5f, 1f, 23f),
                };
            }
            return (bounds, towerStones ? TowerStones : null);
        }

        internal Bounds SuspensionBridgeBounds(Bounds bounds)
        {
            // The lowered Bishan bridge stops just short of the approach.
            // Cover the last NAV cell at the forward end only.
            if (_scene.Is("m01", "1"))
            {
                bounds.center += Vector3.forward * .3f;
                bounds.size += Vector3.forward * .6f;
            }
            return bounds;
        }

#elif PAL3A
        private bool IsFourthTowerFloor => _scene.Is("m11", "4");

        internal bool HasTowerLifts => IsFourthTowerFloor;

        private const float StonePitch = 3.603f;
        private static readonly StoneDeck TowerStones = new(StonePitch, 1.51f, .49f, 2 * StonePitch);

        internal StoneDeck LiftStones => _scene.Is("m11", "8") ? TowerStones : null;

        internal bool VerticalBridge => _scene.Is("m13", "3") || _scene.Is("m13", "4");

        internal bool RestoreBridgeCycle => _scene.IsCity("m13");
#endif
    }
}
