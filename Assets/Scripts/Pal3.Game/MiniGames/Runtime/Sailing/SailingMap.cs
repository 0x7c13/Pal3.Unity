// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using Core.Contract.Enums;
    using Scene;
    using UnityEngine;
    using global::Pal3.MiniGames;

    internal sealed class SailingMap : ISailingMap
    {
        internal readonly Tilemap Tiles;

        internal SailingMap(Tilemap tiles) => Tiles = tiles;

        public bool IsClear(float x, float z) => Tiles.TryGetTile(new Vector3(x, 0, z), 0, out var tile) && tile.DistanceToNearestObstacle > 1;

        public float Height(float x, float z) => Tiles.TryGetTile(new Vector3(x, 0, z), 0, out var tile) ? tile.GameBoxYPosition / 20 : float.NaN;

        public SailingStepResult Destination(float x, float z)
        {
            if (!Tiles.TryGetTile(new Vector3(x, 0, z), 0, out var tile))
                return SailingStepResult.Travel;
            return tile.FloorType == FloorType.Snow ? SailingStepResult.Finished :
                tile.FloorType == FloorType.Mud ? SailingStepResult.Transfer : SailingStepResult.Travel;
        }
    }
}
#endif
