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

    internal static class SailingView
    {
        internal static Quaternion Rotation(float sideSpeed, float speed, SailingMotion motion) =>
            Quaternion.Euler(motion.Pitch, 180 - Mathf.Atan2(sideSpeed, speed) * Mathf.Rad2Deg, 0);

        internal static Vector3 Eye(Vector3 position, float sideSpeed, float speed, SailingMotion motion)
        {
            Vector3 direction = new Vector3(-sideSpeed, 0, speed).normalized;
            if (direction == Vector3.zero)
                direction = Vector3.forward;

            Vector3 eye = position - direction * 13 + Vector3.up * 8.4f;
            if (motion.ImpactFrames == 0)
                return eye;

            // Row_Camera advances distance twice per view and each axis once.
            // At 1.6 units per step the 6/9 limits reset on steps 4/6. The Y
            // reset also resets X's direction, shifting X after the first cycle.
            int tick = SailingSimulation.ImpactDuration - motion.ImpactFrames;
            int y = tick % 4;
            int z = tick % 5;
            int x = tick < 5 ? z : (tick - 1) % 4;
            int distance = tick * 2 % 7;
            Vector3 offset = new Vector3(x == 4 ? 0 : -x, y, z == 4 ? 0 : z);
            return eye + (offset - direction * (distance == 6 ? 0 : distance)) * (1.6f / 20);
        }
    }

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
