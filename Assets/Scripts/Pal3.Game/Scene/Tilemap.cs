// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using Core.Algorithm.PathFinding;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.Primitives;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Navigation;

    using Vector2 = UnityEngine.Vector2;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    public sealed class Tilemap
    {
        // GameBox Tile size to Unity unit size ratio
        private const float NAV_TILE_SIZE = 12f;

        private const int MOVE_COST_STRAIGHT = 10;
        private const int MOVE_COST_DIAGONAL = 14; // sqrt(200)

        private static readonly Vector2Int[] CardinalSteps =
        {
            Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down
        };

        private readonly NavLayer[] _layers;

        public Tilemap(NavFile navFile)
        {
            // Scene mechanisms replace tile arrays without modifying the cached NAV resource.
            _layers = (NavLayer[])navFile.Layers.Clone();
        }

        // These sets belong to this scene, never to the cached NAV resource.
        // Only synchronous field-monster searches read them.
        private readonly Dictionary<int, HashSet<Vector2Int>> _monsterObstacles = new();

#if PAL3
        private readonly HashSet<SceneObjects.SceneObject> _monsterBarriers = new();

        internal void SetMonsterBarrier(SceneObjects.SceneObject obstacle, bool active)
        {
            if (active)
            {
                // The side passages in M24/1 use both operable gates and
                // fixed panels. Monsters are kinematic and cannot rely on
                // the player's physical collision against either one.
                if (obstacle is not SceneObjects.SpecialSwitchObject)
                {
                    if (!obstacle.SceneInfo.Is("m24", "1") || obstacle.ObjectInfo.Id is not (10 or 11 or 12 or 14 or 15 or 16 or 17))
                        return;

                    // An already open gate has no collider on reload. Use Unity's
                    // null check before accessing a possibly missing component.
                    var box = obstacle.GetGameEntity().GetComponent<UnityEngine.BoxCollider>();
                    if (box == null || !box.enabled || box.isTrigger)
                        return;
                }
                _monsterBarriers.Add(obstacle);
            }
            else if (!_monsterBarriers.Remove(obstacle))
                return;

            // Rebuild the union lazily. Removing one of two overlapping
            // obstacles must leave the other's cells blocked.
            _monsterObstacles.Remove(obstacle.ObjectInfo.LayerIndex);
        }

        private readonly HashSet<SceneObjects.SceneObject> _playerBarriers = new();
        private readonly Dictionary<int, PlayerObstacles> _playerObstacles = new();

        private sealed class PlayerObstacles
        {
            internal readonly HashSet<Vector2Int> Cells = new();
            internal readonly HashSet<Vector2Int> Solid = new();
            internal readonly HashSet<Vector2Int> RockTriggers = new();
            internal int? FlowerCenterRow;
            internal Dictionary<Vector2Int, int> ExitDistances;
        }

        private static bool IsJiulongFourTimberRow(SceneObjects.SceneObject obstacle) =>
            obstacle is SceneObjects.SpecialSwitchObject && obstacle.SceneInfo.Is("m02", "1") &&
            obstacle.ObjectInfo.Id is 6 or 8 or 9 or 11 && obstacle.ObjectInfo.Parameters[0] == (int)PlayerActorId.ChangQing;

        internal void SetPlayerBarrier(SceneObjects.SceneObject obstacle, bool active)
        {
            if (active)
            {
                // M16-2 script 1502 swaps two type-25 models. Unlike the standable
                // type-37 flowers, both block their own footprint (param[0] == 0).
                bool blocks = obstacle switch
                {
                    SceneObjects.FallableObstacleObject => obstacle.SceneInfo.Is("m18", "2"),
                    // Only seal the two known crossings. Other timbers guard dead ends
                    // where an old save could otherwise be stranded without Chang Qing.
                    _ when IsJiulongFourTimberRow(obstacle) => true,
                    SceneObjects.SpecialSwitchObject when obstacle.SceneInfo.Is("m02", "1") =>
                        obstacle.ObjectInfo.Id is 19 or 20 && obstacle.ObjectInfo.Parameters[0] == (int)PlayerActorId.ChangQing,
                    SceneObjects.SpecialSwitchObject => obstacle.SceneInfo.Is("m16", "1") &&
                        obstacle.GraphicsEffectType == GraphicsEffectType.PoisonFog,
                    SceneObjects.GeneralSceneObject => obstacle.SceneInfo.Is("m16", "2") &&
                        obstacle.ObjectInfo.Id is 6 or 27 && obstacle.ObjectInfo.Parameters[0] == 0,
                    _ => false
                };
                if (blocks)
                    _playerBarriers.Add(obstacle);
                else if (!_playerBarriers.Remove(obstacle))
                    return;
            }
            else if (!_playerBarriers.Remove(obstacle))
                return;
            _playerObstacles.Remove(obstacle.ObjectInfo.LayerIndex);
        }

        // The two walls of the M06/3 corridor end at different side passages.
        private static readonly UnityEngine.RectInt PenglaiNorthMargin = new(41, 211, 106, 1);
        private static readonly UnityEngine.RectInt PenglaiSouthMargin = new(41, 230, 120, 1);

        internal bool HasPenglaiUndergroundWall
        {
            get; set;
        }

        internal bool HasWesternIceSlide
        {
            get; set;
        }

        internal Vector2Int PreparePointerApproach(int layer, Vector2Int from, HashSet<Vector2Int> obstacles)
        {
            if (!HasPenglaiUndergroundWall || layer != 0)
                return from;

            foreach (Vector2Int tile in PenglaiNorthMargin.allPositionsWithin)
            {
                obstacles.Add(tile);
            }
            foreach (Vector2Int tile in PenglaiSouthMargin.allPositionsWithin)
            {
                obstacles.Add(tile);
            }

            // Start a legacy route one cell towards the corridor interior.
            if (PenglaiNorthMargin.Contains(from))
                return from + Vector2Int.up;
            if (PenglaiSouthMargin.Contains(from))
                return from + Vector2Int.down;
            return from;
        }

        // A long running step can land beyond the exit in a single frame.
        // Check each portal on its own grid, since their origins differ.
        private bool CrossesSlideExit(Vector3 start, Vector3 end, int layer)
        {
            Vector2Int from = GetTilePosition(start, layer);
            Vector2Int to = GetTilePosition(end, layer);

            // The tile range already overlaps the segment on both grid axes.
            // Test the remaining separating axis (the segment normal) so even
            // a short crossing near a portal corner is detected.
            Vector2 normal = new(end.z - start.z, start.x - end.x);
            float radius = .5f * NAV_TILE_SIZE.ToUnityDistance() * (Math.Abs(normal.x) + Math.Abs(normal.y));
            for (int y = Math.Min(from.y, to.y); y <= Math.Max(from.y, to.y); y++)
            {
                for (int x = Math.Min(from.x, to.x); x <= Math.Max(from.x, to.x); x++)
                {
                    Vector2Int tile = new(x, y);
                    if (!TryGetTile(tile, layer, out var floor) || !floor.IsWalkable())
                        continue;
                    Vector3 center = GetWorldPosition(tile, layer);
                    Vector2 offset = new(center.x - start.x, center.z - start.z);
                    if (Math.Abs(Vector2.Dot(offset, normal)) < radius && IsPositionInsidePortalArea(center, layer))
                        return true;
                }
            }
            return false;
        }

        internal bool TryResolvePlayerStep(int layer, Vector3 start, Vector3 end, out Vector3 destination,
            Func<Vector3, bool> hasGround = null, bool playerControlled = false)
        {
            destination = end;
            // M22/4's two low slide sections occupy layer-one columns 101..173.
            // A player can walk back onto a slide at its exit, so guard both
            // directions of a layer change. Keep the portals and underpass open.
            if (HasWesternIceSlide && playerControlled &&
                GetTilePosition(layer == 0 ? end : start, 1).x is >= 101 and <= 173 &&
                (!TryGetTile(end, layer, out var current) || !current.IsWalkable()) &&
                TryGetTile(end, 1 - layer, out var other) && other.IsWalkable() &&
                !IsPositionInsidePortalArea(end, 0))
            {
                // The slide portal is within a long step of the wrong bank.
                // Enter it only via the matching ground portal.
                if (!IsPositionInsidePortalArea(start, 0) && !CrossesSlideExit(start, end, 0))
                    return false;
                if (layer == 0 && !IsPositionInsidePortalArea(end, 1) && !CrossesSlideExit(start, end, 1))
                    return false;
            }

            if (HasPenglaiUndergroundWall && layer == 0 && playerControlled)
            {
                // Keep one tile of clearance, but let old saves walk back out.
                Vector2Int target = GetTilePosition(end, layer);
                if ((PenglaiNorthMargin.Contains(target) &&
                        (end.z <= start.z || !PenglaiNorthMargin.Contains(GetTilePosition(start, layer)))) ||
                    (PenglaiSouthMargin.Contains(target) &&
                        (end.z >= start.z || !PenglaiSouthMargin.Contains(GetTilePosition(start, layer)))))
                {
                    return false;
                }
            }

            if (_playerBarriers.Count == 0)
                return true;

            if (!_playerObstacles.TryGetValue(layer, out var obstacles))
            {
                obstacles = new PlayerObstacles();
                foreach (var obstacle in _playerBarriers)
                {
                    if (obstacle.ObjectInfo.LayerIndex != layer || !obstacle.IsActivated)
                        continue;
                    if (obstacle is SceneObjects.FallableObstacleObject && obstacle.ObjectInfo.Times != 0)
                    {
                        var rect = obstacle.ObjectInfo.TileMapTriggerRect;
                        for (int x = rect.Left; x <= rect.Right; x++)
                        {
                            for (int y = rect.Top; y <= rect.Bottom; y++)
                                obstacles.RockTriggers.Add(new Vector2Int(x, y));
                        }
                    }
                    else if (obstacle is SceneObjects.GeneralSceneObject && obstacle.GetPolyModelRenderer() is { } model)
                    {
                        var transform = (UnityEngine.Transform)obstacle.GetGameEntity().Transform.NativeObject;
                        AddBarrierCells(obstacles.Cells, layer, transform, model.GetMeshBounds(),
                            pad: true, sealEdges: true);
                        if (obstacle.ObjectInfo.Id == 6)
                            obstacles.FlowerCenterRow = GetTilePosition(transform.position, layer).y;
                    }
                    else
                    {
                        var box = obstacle.GetGameEntity().GetComponent<UnityEngine.BoxCollider>();
                        if (box == null || !box.enabled)
                            continue;

                        // In a narrow seam both tile centres can be inside neighbouring boxes.
                        // Allow old saves to move toward the nearest exit without admitting new entries.
                        AddBarrierCells(obstacles.Cells, layer, box.transform, new UnityEngine.Bounds(box.center, box.size),
                            pad: true, sealEdges: true, solid: IsJiulongFourTimberRow(obstacle) ? null : obstacles.Solid);
                    }
                }
                _playerObstacles.Add(layer, obstacles);
            }

            var cells = obstacles.Cells;
            var triggers = playerControlled && obstacles.RockTriggers.Count > 0 ? obstacles.RockTriggers : null;
            if (cells.Count == 0 && triggers == null)
                return true;

            Vector2Int from = GetTilePosition(start, layer);
            Vector2Int to = GetTilePosition(end, layer);
            if (from == to)
                return true;
            if (obstacles.FlowerCenterRow is int row && (cells.Contains(from) || cells.Contains(to)))
            {
                // M16-2 has two approaches to the large flower. The treasure branch
                // meets it north of the centre, the entrance path to the south.
                // Pre-fix saves on the branch or under the petals can only exit south.
                if ((!cells.Contains(from) && from.y >= row) || (!cells.Contains(to) && to.y < row))
                    return false;
                cells = null;
            }
            else if (cells.Contains(from))
            {
                // Old saves can start inside a footprint. Only allow steps towards
                // a nearest free NAV cell, never a shortcut through the barrier.
                if ((from - to).sqrMagnitude > 2 || !CanExitThrough(to))
                    return false;
                if (from.x != to.x && from.y != to.y &&
                    (!CanExitThrough(new Vector2Int(from.x, to.y)) || !CanExitThrough(new Vector2Int(to.x, from.y))))
                    return false;
                if (!cells.Contains(to))
                    return true;
                obstacles.ExitDistances ??= BuildExitDistances(layer, obstacles);
                return obstacles.ExitDistances.GetValueOrDefault(to, int.MaxValue) <
                    obstacles.ExitDistances.GetValueOrDefault(from, int.MaxValue);

                bool CanExitThrough(Vector2Int tile) => !obstacles.Solid.Contains(tile) &&
                    TryGetTile(tile, layer, out var floor) && floor.IsWalkable();
            }

            // A slow frame can skip the void beside a barrier or land on a
            // flower across a gap. A standing platform still counts as ground.
            return HasDirectRoute(layer, start, ref destination, cells, barriersOnly: true,
                intermediateGround: (from - to).sqrMagnitude > 2 ? hasGround : null, stopTiles: triggers);
        }

        private Dictionary<Vector2Int, int> BuildExitDistances(int layer, PlayerObstacles obstacles)
        {
            // Flood inwards from every walkable exit once, only for legacy positions.
            var distances = new Dictionary<Vector2Int, int>();
            var queue = new Queue<Vector2Int>();
            foreach (Vector2Int tile in obstacles.Cells)
            {
                if (!IsOpen(tile))
                    continue;
                foreach (Vector2Int step in CardinalSteps)
                {
                    Vector2Int next = tile + step;
                    if (obstacles.Cells.Contains(next) || !IsOpen(next))
                        continue;
                    distances.Add(tile, 1);
                    queue.Enqueue(tile);
                    break;
                }
            }

            while (queue.Count > 0)
            {
                Vector2Int tile = queue.Dequeue();
                foreach (Vector2Int step in CardinalSteps)
                {
                    Vector2Int next = tile + step;
                    if (!obstacles.Cells.Contains(next) || distances.ContainsKey(next) || !IsOpen(next))
                        continue;
                    distances.Add(next, distances[tile] + 1);
                    queue.Enqueue(next);
                }
            }
            return distances;

            bool IsOpen(Vector2Int tile) => !obstacles.Solid.Contains(tile) &&
                TryGetTile(tile, layer, out var floor) && floor.IsWalkable();
        }

        private void AddBarrierCells(HashSet<Vector2Int> cells, int layer, UnityEngine.Transform transform, UnityEngine.Bounds box,
            bool pad, bool sealEdges = false, HashSet<Vector2Int> solid = null)
        {
            // PAL3 FillMapRect expands the footprint by 1.5 NAV tiles
            // overall. Test tile centres against the rotated box, not
            // its enclosing world-aligned rectangle.
            Vector3 center = transform.TransformPoint(box.center);
            Vector3 half = box.size * .5f;
            if (pad)
            {
                half.x += .45f;
                half.z += .45f;
            }
            int radius = (int)Math.Ceiling(new Vector2(half.x, half.z).magnitude / NAV_TILE_SIZE.ToUnityDistance()) + 1;
            Vector2Int origin = GetTilePosition(center, layer);
            var inverse = transform.worldToLocalMatrix;
            for (int x = origin.x - radius; x <= origin.x + radius; x++)
            {
                for (int y = origin.y - radius; y <= origin.y + radius; y++)
                {
                    Vector2Int tile = new(x, y);
                    if (!IsTilePositionInsideTileMap(tile, layer))
                        continue;
                    Vector3 point = GetWorldPosition(tile, layer);
                    point.y = center.y;
                    Vector3 local = inverse.MultiplyPoint3x4(point) - box.center;
                    if (solid != null && Math.Abs(local.x) <= box.extents.x && Math.Abs(local.z) <= box.extents.z)
                        solid.Add(tile);

                    // Native NAV excludes dist=1. Keep edge walking elsewhere,
                    // but include wall cells touching a sealed passage.
                    float edge = sealEdges && GetTile(tile, layer).DistanceToNearestObstacle == 1
                        ? NAV_TILE_SIZE.ToUnityDistance() * .5f : 0f;
                    if (Math.Abs(local.x) <= half.x + edge && Math.Abs(local.z) <= half.z + edge)
                        cells.Add(tile);
                }
            }
        }
#endif

        internal HashSet<Vector2Int> GetMonsterObstacles(int layer)
        {
            if (_monsterObstacles.TryGetValue(layer, out var cells))
                return cells;

            cells = new HashSet<Vector2Int>();
#if PAL3
            foreach (var obstacle in _monsterBarriers)
            {
                if (obstacle.ObjectInfo.LayerIndex != layer || !obstacle.IsActivated)
                    continue;
                var box = obstacle.GetGameEntity().GetComponent<UnityEngine.BoxCollider>();
                if (box == null)
                    continue;

                bool gate = obstacle is not SceneObjects.SpecialSwitchObject;
                AddBarrierCells(cells, layer, box.transform, new UnityEngine.Bounds(box.center, box.size),
                    pad: gate || obstacle.ObjectInfo.Parameters[0] == (int)PlayerActorId.ChangQing ||
                         obstacle.GraphicsEffectType == GraphicsEffectType.PoisonFog, sealEdges: gate);
            }
#endif
            _monsterObstacles.Add(layer, cells);
            return cells;
        }

        internal bool IsMonsterBarrier(Vector2Int tile, int layer) => GetMonsterObstacles(layer).Contains(tile);

        internal bool IsMonsterTileWalkable(Vector2Int tile, int layer) =>
            TryGetTile(tile, layer, out var floor) && floor.IsWalkable() && !IsMonsterBarrier(tile, layer);

        internal bool HasDirectMonsterRoute(int layer, Vector3 start, Vector3 end, bool barriersOnly = false) =>
            HasDirectRoute(layer, start, ref end, GetMonsterObstacles(layer), barriersOnly);

        // Adjacent walkable cells can be on opposite sides of a cliff.
        // Block the lip farther from the leader's elevation, leaving slopes intact.
        internal void AddFormationCliffs(HashSet<Vector2Int> obstacles, int layer, Vector2Int origin,
            float range, float maxStep)
        {
            if (!TryGetTile(origin, layer, out var start) || !start.IsWalkable())
                return;

            int radius = (int)MathF.Ceiling(range / NAV_TILE_SIZE.ToUnityDistance());
            for (int y = origin.y - radius; y <= origin.y + radius; y++)
            {
                for (int x = origin.x - radius; x <= origin.x + radius; x++)
                {
                    var tile = new Vector2Int(x, y);
                    if (!TryGetTile(tile, layer, out var floor) || !floor.IsWalkable())
                        continue;

                    CheckEdge(tile, floor, new Vector2Int(x + 1, y));
                    CheckEdge(tile, floor, new Vector2Int(x, y + 1));
                    CheckEdge(tile, floor, new Vector2Int(x + 1, y + 1));
                    CheckEdge(tile, floor, new Vector2Int(x - 1, y + 1));
                }
            }

            void CheckEdge(Vector2Int tile, NavTile floor, Vector2Int next)
            {
                if (!TryGetTile(next, layer, out var other) || !other.IsWalkable() ||
                    MathF.Abs(floor.GameBoxYPosition - other.GameBoxYPosition).ToUnityYPosition() <= maxStep)
                    return;

                obstacles.Add(MathF.Abs(floor.GameBoxYPosition - start.GameBoxYPosition) >
                    MathF.Abs(other.GameBoxYPosition - start.GameBoxYPosition) ? tile : next);
            }
        }

        internal bool HasDirectTeamRoute(int layer, Vector3 start, Vector3 end, HashSet<Vector2Int> obstacles) =>
            HasDirectRoute(layer, start, ref end, obstacles, barriersOnly: false);

        private bool HasDirectRoute(int layer, Vector3 start, ref Vector3 end, HashSet<Vector2Int> obstacles, bool barriersOnly,
            Func<Vector3, bool> intermediateGround = null, HashSet<Vector2Int> stopTiles = null)
        {
            GameBoxVector3 minimum = GetLayer(layer).GameBoxMinWorldPosition;
            Vector2 origin = ToGridPosition(start);
            Vector2 destination = ToGridPosition(end);
            Vector2Int current = Vector2Int.FloorToInt(origin);
            Vector2Int target = Vector2Int.FloorToInt(destination);
            if (!IsWalkable(current) || !IsWalkable(target))
                return false;

            // Visit every tile crossed by the ray. Sampling at fixed intervals can miss a corner.
            Vector2 delta = destination - origin;
            Vector2Int step = new(Math.Sign(delta.x), Math.Sign(delta.y));
            Vector2 interval = new(1f / Math.Abs(delta.x), 1f / Math.Abs(delta.y));
            float crossingX = FirstCrossing(origin.x, current.x, step.x, delta.x);
            float crossingY = FirstCrossing(origin.y, current.y, step.y, delta.y);
            while (current != target)
            {
                bool crossX = current.x != target.x && (current.y == target.y || crossingX <= crossingY);
                bool crossY = current.y != target.y && (current.x == target.x || crossingY <= crossingX);
                if (crossX && crossY &&
                    (!IsWalkable(current + new Vector2Int(step.x, 0)) ||
                        !IsWalkable(current + new Vector2Int(0, step.y))))
                    return false;

                float entry = crossX ? crossingX : crossingY;
                if (crossX)
                {
                    current.x += step.x;
                    crossingX += interval.x;
                }
                if (crossY)
                {
                    current.y += step.y;
                    crossingY += interval.y;
                }
                if (!IsWalkable(current) || (intermediateGround != null && current != target &&
                    !intermediateGround(GetWorldPosition(current, layer))))
                    return false;

                // Only the final player tile sends a trigger notification. Stop
                // inside the first crossed trigger, along the actual input ray.
                if (current != target && stopTiles != null && stopTiles.Contains(current))
                {
                    float exit = Math.Min(crossingX, crossingY);
                    end = Vector3.Lerp(start, end, (entry + exit) * .5f);
                    return true;
                }
            }

            return true;

            Vector2 ToGridPosition(Vector3 world)
            {
                GameBoxVector3 point = world.ToGameBoxPosition();
                return new Vector2((point.X - minimum.X) / NAV_TILE_SIZE, (point.Z - minimum.Z) / NAV_TILE_SIZE);
            }

            bool IsWalkable(Vector2Int position) => (obstacles == null || !obstacles.Contains(position)) &&
                (barriersOnly || TryGetTile(position, layer, out var floor) && floor.IsWalkable());

            static float FirstCrossing(float origin, int tile, int step, float delta) =>
                step == 0 ? float.PositiveInfinity : (tile + (step > 0 ? 1 : 0) - origin) / delta;
        }

        public int GetLayerCount()
        {
            return _layers.Length;
        }

        public bool IsTilePositionInsideTileMap(Vector2Int tilePosition, int layerIndex)
        {
            return tilePosition.x >= 0 && tilePosition.x < _layers[layerIndex].Width &&
                   tilePosition.y >= 0 && tilePosition.y < _layers[layerIndex].Height;
        }

        public Vector3 GetWorldPosition(Vector2Int tilePosition, int layerIndex)
        {
            bool isInside = IsTilePositionInsideTileMap(tilePosition, layerIndex);
            NavLayer currentLayer = _layers[layerIndex];
            GameBoxVector3 position = new(
                currentLayer.GameBoxMinWorldPosition.X + (tilePosition.x + 1 / 2f) * NAV_TILE_SIZE,
                isInside ? GetTile(tilePosition, layerIndex).GameBoxYPosition : 0f,
                currentLayer.GameBoxMinWorldPosition.Z + (tilePosition.y + 1 / 2f) * NAV_TILE_SIZE);
            return position.ToUnityPosition();
        }

        public Vector2Int GetTilePosition(Vector3 position, int layerIndex)
        {
            GameBoxVector3 gameBoxPosition = position.ToGameBoxPosition();
            NavLayer currentLayer = _layers[layerIndex];
            return new Vector2Int(
                (int)((gameBoxPosition.X - currentLayer.GameBoxMinWorldPosition.X) / NAV_TILE_SIZE),
                (int)((gameBoxPosition.Z - currentLayer.GameBoxMinWorldPosition.Z) / NAV_TILE_SIZE));
        }

        internal int GetStaticObjectLayer(Vector3 position, int authoredLayer)
        {
            // Some SCN objects retain a layer from a different room layout.
            // Only use this for static anchors. Preserve the authored layer unless
            // another layer has walkable ground directly under the object.
            if (_layers.Length == 1)
                return 0;
            if (authoredLayer >= 0 && authoredLayer < _layers.Length &&
                TryGetTile(position, authoredLayer, out var original) && original.IsWalkable())
                return authoredLayer;

            for (int layer = 0; layer < _layers.Length; layer++)
            {
                if (layer != authoredLayer && TryGetTile(position, layer, out var floor) && floor.IsWalkable() &&
                    Math.Abs(position.y - floor.GameBoxYPosition.ToUnityYPosition()) <= NAV_TILE_SIZE.ToUnityDistance())
                    return layer;
            }
            return authoredLayer;
        }

        public bool TryGetTile(Vector3 position, int layerIndex, out NavTile tile)
        {
            tile = default;
            Vector2Int tilePosition = GetTilePosition(position, layerIndex);
            return TryGetTile(tilePosition, layerIndex, out tile);
        }

        public bool TryGetTile(Vector2Int tilePosition, int layerIndex, out NavTile tile)
        {
            tile = default;
            if (!IsTilePositionInsideTileMap(tilePosition, layerIndex))
                return false;
            tile = GetTile(tilePosition, layerIndex);
            return true;
        }

        private NavTile GetTile(Vector2Int position, int layerIndex)
        {
            NavLayer currentLayer = _layers[layerIndex];
            return currentLayer.Tiles[position.x + position.y * currentLayer.Width];
        }

        public NavLayer GetLayer(int layerIndex)
        {
            return _layers[layerIndex];
        }

        // Older saves can already be several steps inside an expanded empty
        // slot. Permit moving within that same square only from off the NAV.
        internal bool CanLeaveLegacyPortal(Vector3 from, Vector3 to, int layer, int otherLayer)
        {
            bool Inside(Vector3 position, int index)
            {
                var tile = GetTilePosition(position, index);
                return tile.x is >= -1 and <= 1 && tile.y is >= -1 and <= 1;
            }

            bool SameSlot(int index) => Inside(to, index) && Inside(from, index) &&
                Array.Exists(_layers[index].Portals, rect => rect.IsEmpty);

            return (SameSlot(layer) || SameSlot(otherLayer)) &&
                (!TryGetTile(from, layer, out var start) || !start.IsWalkable()) &&
                !IsPositionInsidePortalArea(from, layer) && !IsPositionInsidePortalArea(from, otherLayer);
        }

        public bool IsPositionInsidePortalArea(Vector3 position, int layerIndex)
        {
            Vector2Int tilePosition = GetTilePosition(position, layerIndex);

            NavLayer currentLayer = _layers[layerIndex];

            foreach (GameBoxRect portalRect in currentLayer.Portals)
            {
                // Empty slots are not point portals. Expanding them would
                // allow movement through a 3x3 square at the layer origin.
                if (portalRect.IsEmpty)
                    continue;

                // The original game gives two adjacent portals a 1 unit gap,
                // so we need to smartly tweak the portal rect to make sure
                // the gap is removed, so that player can walk between two
                // adjacent portals freely.

                int horizontalLength = portalRect.Right - portalRect.Left;
                int verticalLength = portalRect.Bottom - portalRect.Top;

                GameBoxRect tweakedRect = new()
                {
                    Left = horizontalLength > verticalLength ? portalRect.Left : portalRect.Left - 1,
                    Right = horizontalLength > verticalLength ? portalRect.Right : portalRect.Right + 1,
                    Top = horizontalLength < verticalLength ? portalRect.Top : portalRect.Top - 1,
                    Bottom = horizontalLength < verticalLength ? portalRect.Bottom : portalRect.Bottom + 1
                };

                if (tweakedRect.IsPointInsideRect(tilePosition.x, tilePosition.y))
                    return true;
            }

            return false;
        }

        public Vector2Int[] FindPathToTilePositionThreadSafe(Vector2Int from,
            Vector2Int to,
            int layerIndex,
            HashSet<Vector2Int> obstacles,
            bool requireReachable = false,
            bool[] walkability = null)
        {
            NavLayer currentLayer = _layers[layerIndex];
            if (walkability != null && walkability.Length != currentLayer.Tiles.Length)
                throw new ArgumentException("Path walkability must match the selected NAV layer.", nameof(walkability));

            bool IsWalkable(Vector2Int position) => walkability == null
                ? GetTile(position, layerIndex).IsWalkable()
                : walkability[position.x + position.y * currentLayer.Width];

            if (!IsTilePositionInsideTileMap(from, layerIndex))
            {
                EngineLogger.LogWarning("[From] position is not inside tilemap bounds");
                return Array.Empty<Vector2Int>();
            }

            if (!IsTilePositionInsideTileMap(to, layerIndex))
            {
                EngineLogger.LogWarning("[To] position is not inside tilemap bounds");
                return Array.Empty<Vector2Int>();
            }

            // In case "to" position is not walkable, we try to get a walkable tile right
            // next to the "to" tile to compensate (if there is any walkable tile right next to it).
            if (!IsWalkable(to))
            {
                if (requireReachable)
                    return Array.Empty<Vector2Int>();

                if (TryGetAdjacentWalkableTile(to, layerIndex, out Vector2Int nearestWalkableTile, walkability))
                {
                    to = nearestWalkableTile;
                }
                else
                {
                    EngineLogger.LogWarning("[To] position is not walkable");
                    return Array.Empty<Vector2Int>();
                }
            }

            List<Vector2Int> path = new();

            bool IsObstacle((int x, int y) position)
            {
                Vector2Int pos = new Vector2Int(position.x, position.y);

                // Ordinary movement tolerates obstacles immediately beside either endpoint.
                if (obstacles.Contains(pos) && (requireReachable ||
                    (Vector2Int.Distance(from, pos) > 1 && Vector2Int.Distance(to, pos) > 1)))
                    return true;
                int index = position.x + position.y * currentLayer.Width;

                return walkability == null ? !currentLayer.Tiles[index].IsWalkable() : !walkability[index];
            }

            int GetDistanceCost((int x, int y) fromTile, (int x, int y) toTile)
            {
                int xDistance = Math.Abs(fromTile.x - toTile.x);
                int yDistance = Math.Abs(fromTile.y - toTile.y);
                int remaining = Math.Abs(xDistance - yDistance);
                return MOVE_COST_DIAGONAL * Math.Min(xDistance, yDistance) +
                       MOVE_COST_STRAIGHT * remaining +
                       GetTileExtraWeight(GetTile(new Vector2Int(toTile.x, toTile.y), layerIndex));
            }

            IList<(int x, int y)> result = LazyThetaStarPathFinder.FindPath(
                (from.x, from.y),
                (to.x, to.y),
                (currentLayer.Width, currentLayer.Height),
                IsObstacle,
                GetDistanceCost,
                requireReachable);

            // The legacy permissive planner can return an isolated goal when
            // no route exists. A captured bridge floor must still connect back
            // to the actor before its start point is removed from the result.
            if (walkability != null && (result.Count == 0 || result[0].x != from.x || result[0].y != from.y))
                return Array.Empty<Vector2Int>();

            for (int i = 0; i < result.Count; i++)
            {
                if (i == 0 && result[i].x == from.x && result[i].y == from.y)
                    continue;
                path.Add(new Vector2Int(result[i].x, result[i].y));
            }

            return path.ToArray();
        }

        internal HashSet<Vector2Int> GetReachableFormationTiles(Vector2Int origin, Vector2Int center,
            int layer, float maxWorldDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken = default)
        {
            var reachable = new HashSet<Vector2Int>();
            if (!TryGetTile(origin, layer, out NavTile start) || !start.IsWalkable())
                return reachable;

            int radius = (int)MathF.Ceiling(maxWorldDistance / NAV_TILE_SIZE.ToUnityDistance());
            var queue = new Queue<Vector2Int>();
            reachable.Add(origin);
            queue.Enqueue(origin);

            // Strict diagonals require both cardinal side tiles to be open, so cardinal connectivity suffices.
            while (queue.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested)
                    return new HashSet<Vector2Int>();
                Vector2Int tile = queue.Dequeue();
                foreach (Vector2Int step in CardinalSteps)
                {
                    Vector2Int next = tile + step;
                    if (Math.Abs(next.x - center.x) > radius || Math.Abs(next.y - center.y) > radius ||
                        obstacles.Contains(next) || !TryGetTile(next, layer, out NavTile nextTile) ||
                        !nextTile.IsWalkable() || !reachable.Add(next))
                        continue;

                    queue.Enqueue(next);
                }
            }

            return reachable;
        }

        internal bool TryGetWalkableEdge(Vector3 position, int layerIndex, out Vector3 recovered)
        {
            // Stay on the near side of even a one-tile wall. Preserve the coordinate
            // along the wall and step just inside the adjacent tile to avoid rounding.
            float halfTile = NAV_TILE_SIZE.ToUnityDistance() * 0.5f;
            float inset = halfTile - 0.01f;
            float bestSquared = halfTile * halfTile;
            Vector2Int origin = GetTilePosition(position, layerIndex);
            recovered = position;
            bool found = false;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Vector2Int neighbor = origin + new Vector2Int(dx, dy);
                    if (!TryGetTile(neighbor, layerIndex, out var tile) || !tile.IsWalkable())
                        continue;

                    Vector3 center = GetWorldPosition(neighbor, layerIndex);
                    if (MathF.Abs(center.y - position.y) > 0.2f)
                        continue;

                    Vector3 candidate = new(
                        Math.Clamp(position.x, center.x - inset, center.x + inset),
                        center.y,
                        Math.Clamp(position.z, center.z - inset, center.z + inset));
                    float squared = (candidate - position).sqrMagnitude;
                    if (squared >= bestSquared)
                        continue;

                    recovered = candidate;
                    bestSquared = squared;
                    found = true;
                }
            }

            return found;
        }

        // Get a walkable tile right next to the tile if any.
        public bool TryGetAdjacentWalkableTile(Vector2Int position, int layerIndex, out Vector2Int nearestWalkableTile)
        {
            return TryGetAdjacentWalkableTile(position, layerIndex, out nearestWalkableTile, null);
        }

        private bool TryGetAdjacentWalkableTile(Vector2Int position, int layerIndex,
            out Vector2Int nearestWalkableTile, bool[] walkability)
        {
            foreach (Direction direction in DirectionUtils.AllDirections)
            {
                Vector2Int tile = position + DirectionUtils.ToVector2Int(direction);
                if (!IsTilePositionInsideTileMap(tile, layerIndex))
                    continue;
                if (walkability == null ? GetTile(tile, layerIndex).IsWalkable() :
                    walkability[tile.x + tile.y * _layers[layerIndex].Width])
                {
                    nearestWalkableTile = tile;
                    return true;
                }
            }

            nearestWalkableTile = position;
            return false;
        }

        public void MarkFloorTypeAsObstacle(FloorType floorType, bool isObstacle)
        {
            for (int i = 0; i < _layers.Length; i++)
            {
                NavTile[] newTiles = new NavTile[_layers[i].Tiles.Length];

                for (int j = 0; j < _layers[i].Tiles.Length; j++)
                {
                    NavTile navTile = _layers[i].Tiles[j];

                    if (navTile.FloorType == floorType)
                    {
                        navTile.IsObstacle = isObstacle;
                    }

                    newTiles[j] = navTile;
                }

                _layers[i].Tiles = newTiles;
            }
        }

        // Add some weights to the tiles near obstacle.
        private int GetTileExtraWeight(NavTile tile)
        {
            return tile.DistanceToNearestObstacle switch
            {
                1 => 20,
                2 => 10,
                3 => 5,
                4 => 0,
                5 => 0,
                6 => 0,
                7 => 0,
                _ => 0
            };
        }
    }
}
