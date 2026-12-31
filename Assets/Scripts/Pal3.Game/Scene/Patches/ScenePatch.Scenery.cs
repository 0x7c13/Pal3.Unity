// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        // These gates and moving walls already have physical collision, including
        // authored offsets. Do not superimpose a second NAV wall on them.
        internal bool UsesMeshCollider(in ScnObjectInfo info) =>
#if PAL3
            _scene.Is("m10", "5") && info.Id == 18 ||
            _scene.Is("m15", "2") && info.Id == 15 ||
            info.Parameters[0] == 0 && (_scene.IsCity("m24") ||
                _scene.IsCity("m22") && !IsPassableIndicator(info));
#elif PAL3A
            _scene.Is("m03", "1") && info.Id == 46 ||
            _scene.Is("m12", "1") && info.Id == 15 ||
            _scene.Is("m18", "4") && info.Id == 11;
#endif

#if PAL3
        private bool IsPassableIndicator(in ScnObjectInfo info) => _scene.Is("m22", "3") && info.Id == 45;

        internal bool IsDivineTreeFlower(in ScnObjectInfo info) => _scene.Is("m16", "2") && info.Id is 6 or 27 && info.Parameters[0] == 0;
#endif

        internal Vector2Int? NavigationOpening(in ScnObjectInfo info)
        {
#if PAL3
            // Guest #11 blocks the short exit from (9,24). Leave the
            // outer corner of the bench clear for ground taps and walking.
            if (info.Id == 3 && _scene.Is("q01", "xn01a"))
                return new Vector2Int(9, 23);
            // The seated guest (#14) closes the other end of the aisle.
            // Old saves at (19,2) or (20,2) need the tip of this bench clear.
            if (info.Id == 8 && _scene.Is("q11", "n04"))
                return new Vector2Int(18, 2);
            // The two guests and the wall enclose (18,22) behind this bench.
            if (info.Id == 5 && _scene.Is("q16", "n06"))
                return new Vector2Int(18, 21);
#endif
            return null;
        }

        internal bool IgnoreSceneryBarrier(in ScnObjectInfo info)
        {
#if PAL3
            // The two flowers have a padded one-way barrier.
            return IsDivineTreeFlower(info) || IsPassableIndicator(info);
#elif PAL3A
            // Both tiles of this stool are needed to leave (26,43) past guest 13.
            // The decks and tilted beams above the road are walkable.
            return _scene.Is("q06", "n12") && info.Id == 9 ||
                _scene.Is("q04", "wn") && info.Id is 18 or 19 or 25 ||
                _scene.Is("q04", "wb") && info.Id == 7 ||
                (_scene.Is("q04", "n") || _scene.Is("q04", "ny")) && info.Id == 10 ||
                _scene.Is("m19", "1") && info.Id is 1 or 2 ||
                _scene.Is("m16", "2") && info.Id is 43 or 44 or 45;
#endif
        }

#if PAL3A
        internal Vector3? MeshColliderOffset(int id)
        {
            if (_scene.Is("m12", "1") && id == 15)
                return new Vector3(2.5f, 0f, 0f);
            if (_scene.Is("m18", "4") && id == 11)
                return new Vector3(1f, 0f, 1f);
            return null;
        }

        // The SCN tilt buries opposite corners of the otherwise level slab.
        internal Core.Primitives.GameBoxVector3? DisplayRotation(in ScnObjectInfo info) =>
            IsInnerCityDungeonBridge(info) ? new Core.Primitives.GameBoxVector3(-.5f, info.GameBoxYRotation, 0f) : null;

        private bool IsInnerCityDungeonBridge(in ScnObjectInfo info) => info.Id == 1 &&
            info.Type == SceneObjectType.General && _scene.Is("m19", "1") &&
            string.Equals(info.Name, "_1.pol", StringComparison.OrdinalIgnoreCase);
#endif

        // Apply the same bank alignment on first load and on archive replay.
        // Keep the SCN coordinates and the actual transfer triggers unchanged.
        internal Vector3 AlignDisplay(in ScnObjectInfo info, Vector3 position)
        {
#if PAL3A
            // Rest the letter on Nangong Huang's hand during the C08 offering pose.
            if (info.Id == 5 && _scene.Is("q03", "n04") &&
                string.Equals(info.Name, "jqg", StringComparison.OrdinalIgnoreCase))
                return position + new Vector3(.2f, .03f, -.04f);
            if (IsInnerCityDungeonBridge(info))
                return position + Vector3.up * .09f;
            // The animated markers run behind the near floating post. Anchor
            // them on the approach, as on the daytime Q04/n side.
            if (info.Type == SceneObjectType.General &&
                string.Equals(info.Name, "wz06.cvd", StringComparison.OrdinalIgnoreCase))
            {
                if (info.Id == 68 && _scene.Is("q04", "wn"))
                    return position + new Vector3(3.8f, 0f, -3.8f);
                if (info.Id == 33 && _scene.Is("m19", "1"))
                    return position + new Vector3(-2.3f, 0f, 2.6f);
            }
#endif
            return position;
        }
    }
}
