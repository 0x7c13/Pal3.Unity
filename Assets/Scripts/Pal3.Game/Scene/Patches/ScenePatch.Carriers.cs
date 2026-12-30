// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using SceneObjects;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
#if PAL3
        internal float CarrierPadding(in ScnObjectInfo info, float padding)
        {
            // These stops leave a gap beyond the last walkable tile. Use the
            // horizontal padding from PAL3 SceneObj::FillMapRect (type 5).
            if (_scene.Is("m20", "3") || _scene.Is("m20", "4") ||
                (_scene.Is("m25", "2") && info.Id == 7))
                padding *= 2.5f;
            return padding + BoardingPadding(info.Id);
        }
#endif

        internal Bounds CarrierBounds(in ScnObjectInfo info, Bounds bounds)
        {
#if PAL3
            if (HasIntermediateStops(info))
            {
                bounds = new Bounds
                {
                    center = bounds.center,
                    size = new Vector3(8.5f, 13.5f, 8.5f),
                };
            }
#elif PAL3A
            if (_scene.Is("m10", "2") &&
                (info.Name.Equals("_f.pol", StringComparison.OrdinalIgnoreCase) ||
                 info.Name.Equals("_g.pol", StringComparison.OrdinalIgnoreCase)))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.3f, 0f),
                    size = new Vector3(6f, 0.7f, 6f),
                };
            }
#endif
            return bounds;
        }

        internal Vector2Int? BoardingTile(MovableCarrierObject carrier)
        {
#if PAL3
            if (_scene.Is("m17", "6") && !carrier.IsNearFirstWaypoint())
            {
                if (carrier.ObjectInfo.Id == 7)
                    return new(155, 134);
                if (carrier.ObjectInfo.Id == 9)
                    return new(191, 171);
            }
            if (_scene.Is("m25", "2"))
            {
                if (carrier.ObjectInfo.Id == 7 && !carrier.IsNearFirstWaypoint())
                    return new(224, 66);
                if (carrier.ObjectInfo.Id == 8 && carrier.IsNearFirstWaypoint())
                    return new(51, 116);
            }
#elif PAL3A
            if (_scene.Is("m07", "3") && carrier.ObjectInfo.Id == 3 && !carrier.IsNearFirstWaypoint())
                return new(127, 127);
#endif
            return null;
        }

#if PAL3
        // The bank reached by carrier 7 leads to the back of carrier 10.
        // It must wait for switch 6 even when approached from that side.
        internal bool RequiresCarrierSwitch(int id) => _scene.Is("m17", "6") && id == 10;

        internal bool HasIntermediateStops(in ScnObjectInfo info) => _scene.Is("m23", "5") &&
            info.Name.Equals("_d.pol", StringComparison.OrdinalIgnoreCase);

        internal bool RequiresFootContact(int id) =>
            IsFourthTowerFloor && id is 18 or 19 or 21 or 26 || _scene.Is("m25", "2") && id == 7;

        // Enlarge only the boarding trigger, not the disembark distance.
        internal float BoardingPadding(int id)
        {
            if (RequiresFootContact(id))
                return IsFourthTowerFloor && id != 26 ? 18f.ToUnityDistance() : 12f.ToUnityDistance();
            if (_scene.Is("m17", "4") || _scene.Is("m17", "6") && id is 7 or 10)
                return 18f.ToUnityDistance();
            return 0f;
        }

        internal bool ApproachFromBank(MovableCarrierObject carrier)
        {
            int id = carrier.ObjectInfo.Id;
            return IsFourthTowerFloor && id is 18 or 19 or >= 21 and <= 27 ||
                _scene.Is("m17", "6") && (id == 8 || id == 9 && carrier.IsNearFirstWaypoint());
        }

        internal int NeighbouringRaft(int id, Vector2Int start) => id switch
        {
            22 when IsFourthTowerFloor && start.y == 201 && start.x <= 171 => 19,
            25 when IsFourthTowerFloor && start.y == 277 && start.x >= 190 => 21,
            _ => -1,
        };
#elif PAL3A
        // M11/5 checks the carrier switch at touch time (0x425F65).
        internal bool RequiresCarrierSwitch(int id) => _scene.Is("m11", "5");

        internal bool StartsCarrierGroup(in ScnObjectInfo info) =>
            _scene.Is("m07", "2") && info.LinkedObjectGroupId != 0;

        internal bool LeaveAlongDeck(int id, bool atStart) => _scene.Is("m07", "3") && id == 7 && !atStart;
#endif
    }
}
