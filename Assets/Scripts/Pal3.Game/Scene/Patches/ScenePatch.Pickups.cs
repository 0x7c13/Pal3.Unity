// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using Core.DataReader.Scn;
    using SceneObjects;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        // Furniture and NPCs block closer approaches. The nearest connected tiles
        // are about 3.9–4.6 units from the mesh or hidden investigation box.
        // Keep the longer reach local so nearby pickups cannot steal a jump.
        private bool IsBehindFurniture(in ScnObjectInfo info) => (info.Id, info.Parameters[0]) switch
        {
#if PAL3
            (3, 6005) => _scene.Is("q01", "bn07") && info.Parameters[1] == 1,
            (1, 6206) => _scene.Is("q05", "n14"),
            (2, 6212) => _scene.Is("q05", "n14a"),
            (2, 6231) => _scene.Is("q09", "cn02b"),
            (2, 6202) => _scene.Is("q16", "n02c"),
            (4, 6230) => _scene.Is("q16", "n09"),
            (2, 6211) => _scene.Is("q13", "n01a"),
#elif PAL3A
            (2, 6341) => _scene.Is("q01", "n01"),
            (2, 6331) => _scene.Is("q02", "hn05"),
            (2, 6406) => _scene.Is("q09", "bn02b"),
#endif
            _ => false
        };

        // PAL3 SceneObj::Common_DistRestrict allows nine 12-GB role radii.
        internal float? PickupReach(in ScnObjectInfo info) => IsBehindFurniture(info) ? 9f * 12f / 20f : null;

#if PAL3
        internal bool? CanReach(SceneObject target, Vector3 player, int layer)
        {
            // The sluice handle is on the upper bank, on the same NAV layer.
            var info = target.ObjectInfo;
            if (target is SwitchObject && _scene.Is("m01", "1") && info.Id == 9)
                return player.y >= target.GetGameEntity().Transform.Position.y - 1.8f;
            if (target is CollectableObject && IsBehindFurniture(info) && info.Parameters[1] == 1)
                return info.LayerIndex == layer;
            return null;
        }

        // Tower VI's suspended item is two tiles outside its aisle.
        internal Vector2Int ApproachTile(int id, Vector2Int tile) =>
            _scene.Is("m17", "5") && id == 9 && tile == new Vector2Int(196, 37)
                ? new Vector2Int(196, 39) : tile;
#endif

        internal Bounds PickupBounds(in ScnObjectInfo info, Bounds bounds)
        {
#if PAL3
            // The guiding bee hangs eight units above its only floor. Let
            // the player inspect it from below without moving its mesh.
            if (info.Id == 9 && info.Parameters[0] == 6401 && _scene.Is("q10", "q10"))
                bounds.Encapsulate(bounds.center - Vector3.up * 8f);
#endif
            return bounds;
        }
    }
}
