// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using UnityEngine;

    internal readonly partial struct ScenePatch
    {
        internal void ConfigureNavigation(Tilemap map)
        {
#if PAL3
            if (_scene.Is("m01", "1"))
                RestoreBishanLotusBank(map);
            if (_scene.Is("m17", "3"))
                RestoreTowerChestWallMargin(map);
            // Script 1001 removes the boxes for Xuejian's walk to the painting.
            // Row 6 is clear across the entire width of both boxes.
            if (_scene.Is("q05", "n02"))
                map.RegisterStaticBarriers(recoveryRow: 6, 7, 8);
#elif PAL3A
            if (_scene.Is("m03", "1"))
                CloseLvluozhangExitBoundary(map);
#endif
        }

#if PAL3
        internal bool BlocksMonsters(int id) => _scene.Is("m24", "1") && id is 10 or 11 or 12 or 14 or 15 or 16 or 17;

        internal bool BlockFallenObstacle => _scene.Is("m18", "2");

        // Only seal two crossings. Other timbers guard dead ends where old
        // saves could strand the party without Chang Qing.
        internal bool SealsTimberRow(in ScnObjectInfo info) => _scene.Is("m02", "1") &&
            info.Id is 6 or 8 or 9 or 11 && info.Parameters[0] == (int)PlayerActorId.ChangQing;

        internal bool BlocksCrossing(in ScnObjectInfo info, GraphicsEffectType effect) =>
            SealsTimberRow(info) ||
            _scene.Is("m02", "1") && info.Id is 19 or 20 && info.Parameters[0] == (int)PlayerActorId.ChangQing ||
            _scene.Is("m16", "1") && effect == GraphicsEffectType.PoisonFog;

        // Script 1502 swaps the two flower models. While #6 is present,
        // old saves under the petals can exit south toward the entrance.
        internal Predicate<Vector2Int> BarrierExitSide(in ScnObjectInfo info, Vector2Int center) =>
            IsDivineTreeFlower(info) && info.Id == 6 ? tile => tile.y >= center.y : null;

        // The back of each chair lies between tile centres.
        internal float? BarrierPadding(int id) =>
            _scene.Is("q09", "cn11") && id is 3 or 4 ? 1.5f * Tilemap.TileSize : null;

        internal bool TakeoffOnly => _scene.Is("m15", "b1");

        internal bool UseDirectionalJump => TakeoffOnly || _scene.Is("m10", "2");

        // Five rim cells report zero instead of either overlapping surface.
        internal bool IsFalseFloor(int layer, Vector2Int tile, float height) =>
            layer == 1 && tile.y == 79 && tile.x is >= 14 and <= 18 && height == 0f && _scene.Is("m10", "2");

        // On the Tang Manor side of Bishan these jump markers span the only
        // flat approach to the lotus path. There is no jump trigger here.
        private static void RestoreBishanLotusBank(Tilemap map)
        {
            if (map.GetLayerCount() == 0 || map.GetLayer(0).Width <= 226 || map.GetLayer(0).Height <= 238)
                return;

            var layer = map.EditGroundTiles();
            for (int y = 235; y <= 238; y++)
            {
                for (int x = 223; x <= 226; x++)
                {
                    ref var tile = ref layer.Tiles[x + y * layer.Width];
                    if (tile.FloorType == FloorType.Jumpable && tile.DistanceToNearestObstacle > 1)
                        tile.FloorType = FloorType.Grass;
                }
            }
        }

        private static void RestoreTowerChestWallMargin(Tilemap map)
        {
            // Box35 ends at row 21.5 outside the water chest. Row 22 touches
            // the wall along the entire passage and lacks the usual capsule margin.
            if (map.GetLayerCount() == 0 || map.GetLayer(0).Width <= 37 || map.GetLayer(0).Height <= 22)
                return;

            var layer = map.EditGroundTiles();
            for (int x = 25; x <= 37; x++)
            {
                ref var tile = ref layer.Tiles[x + 22 * layer.Width];
                if (tile.IsWalkable())
                {
                    map.RegisterWallMargin(new Vector2Int(x, 22));
                    tile.DistanceToNearestObstacle = 1;
                }
            }
        }

#elif PAL3A
        // The upper and lower branches share one NAV layer in both rooms.
        internal float? BranchDropLimit => _scene.Is("m16", "1") || _scene.Is("m16", "3") ? 5.5f : null;

        // The narrow paths zigzag along the upper banks of these jump areas.
        // The lower banks share the trigger, but need no steering assistance.
        internal int JumpSlideLimit(int areaId, float height)
        {
            if (_scene.Is("m16", "1") && areaId is 62 or 63 && height >= 150f.ToUnityYPosition() ||
                _scene.Is("m16", "3") && areaId is 19 or 22 && height >= 100f.ToUnityYPosition())
                return 34;
            return 0;
        }

        // At a stair-shaped rim, keep only the input component along the open
        // side. Require a diagonal continuation so we never steer around a gap.
        internal static Vector3? BranchCornerStep(GameScene scene, int layer, Vector3 position, Vector3 direction)
        {
            if (MathF.Abs(direction.x) < .5f || MathF.Abs(direction.z) < .5f)
                return null;

            var map = scene.GetTilemap();
            var from = map.GetTilePosition(position, layer);
            int dx = -Math.Sign(direction.x);
            int dz = Math.Sign(direction.z);
            bool Open(int x, int z) =>
                map.TryGetTile(new Vector2Int(from.x + x, from.y + z), layer, out var tile) &&
                tile.IsWalkable() && MathF.Abs(tile.GameBoxYPosition.ToUnityYPosition() - position.y) <= scene.MaxWalkingStep;

            bool alongX = Open(dx, 0);
            if (alongX == Open(0, dz) || !Open(dx, dz))
                return null;

            return alongX ? Vector3.right * direction.x : Vector3.forward * direction.z;
        }

        internal bool CanJumpUpBranch(Tilemap map, int layer, Vector2Int from, Vector2Int destination,
            float startHeight, float extraRise)
        {
            // Area 69 slopes down just behind the tip. The upper bank is 76–78
            // units above these cells, with another walkable cell before the lip.
            if (_scene.Is("m16", "1") && from.x == 194 && from.y is 258 or 259 && extraRise <= 8f.ToUnityDistance())
                return true;

            // Elsewhere the wall margin hides the rising edge of the branch.
            if (extraRise > 6f.ToUnityDistance() || !map.TryGetTile(from, layer, out var origin) || origin.DistanceToNearestObstacle != 2)
                return false;
            var edge = from + new Vector2Int(Math.Sign(destination.x - from.x), Math.Sign(destination.y - from.y));
            if (!map.TryGetTile(edge, layer, out var tile) || !tile.HasGround() || tile.DistanceToNearestObstacle != 1)
                return false;
            float rise = tile.GameBoxYPosition.ToUnityYPosition() - startHeight;
            return rise > .001f && rise <= 12f.ToUnityDistance();
        }

        private static void CloseLvluozhangExitBoundary(Tilemap map)
        {
            if (map.GetLayerCount() == 0)
                return;
            var layer = map.GetLayer(0);
            if (layer.Width != 449 || layer.Height != 518)
                return;

            // M03/1 has a flat sheet of walkable NAV beyond the world map exit.
            // Keep script 1001's stepped trigger rectangles, including the two
            // rows at each step. Canceling the map must not let us walk through.
            map.RegisterExitRecovery(new Vector2Int(153, 151));
            layer = map.EditGroundTiles();
            for (int y = 0; y <= 230; y++)
            {
                int end = y switch
                {
                    < 136 => 164,
                    < 140 => 158,
                    < 158 => 156 - 2 * ((y - 140) / 2),
                    < 160 => 141,
                    _ => 140
                };
                int row = y * layer.Width;
                for (int x = 0; x < end; x++)
                    layer.Tiles[row + x].DistanceToNearestObstacle = 0;
            }
        }
#endif
    }
}
