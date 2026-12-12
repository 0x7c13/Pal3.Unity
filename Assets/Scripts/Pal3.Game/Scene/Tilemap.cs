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

        public bool IsPositionInsidePortalArea(Vector3 position, int layerIndex)
        {
            Vector2Int tilePosition = GetTilePosition(position, layerIndex);

            NavLayer currentLayer = _layers[layerIndex];

            foreach (GameBoxRect portalRect in currentLayer.Portals)
            {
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
