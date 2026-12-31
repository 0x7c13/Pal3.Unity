// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Linq;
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

    public sealed partial class Tilemap
    {
        // GameBox Tile size to Unity unit size ratio
        private const float NAV_TILE_SIZE = 12f;

        internal static float TileSize => NAV_TILE_SIZE.ToUnityDistance();

        private const int MOVE_COST_STRAIGHT = 10;
        private const int MOVE_COST_DIAGONAL = 14; // sqrt(200)

        private static readonly Vector2Int[] CardinalSteps =
        {
            Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down
        };

        private static readonly Vector2Int[] NarrowSteps =
        {
            new(1, 1), new(1, -1), new(-1, 1), new(-1, -1)
        };

        private readonly NavLayer[] _layers;
        private readonly NavMeshData[] _meshData;

        public Tilemap(NavFile navFile)
        {
            // Scene mechanisms replace tile arrays without modifying the cached NAV resource.
            _layers = (NavLayer[])navFile.Layers.Clone();
            _meshData = navFile.MeshData;
        }

        private NavTile[] _originalGroundTiles;

        // Patches edit only this scene's copy, never the cached NAV.
        internal NavLayer EditGroundTiles()
        {
            ref var layer = ref _layers[0];
            if (_originalGroundTiles == null)
            {
                _originalGroundTiles = layer.Tiles;
                layer.Tiles = (NavTile[])layer.Tiles.Clone();
            }
            return layer;
        }

        // These sets belong to this scene, never to the cached NAV resource.
        // Only synchronous field-monster searches read them.
        private readonly Dictionary<int, HashSet<Vector2Int>> _monsterObstacles = new();
        private long _monsterRouteVersion;

        internal long MonsterRouteVersion
        {
            get
            {
#if PAL3
                return _monsterRouteVersion;
#elif PAL3A
                // SurfaceVersion flushes pending changes and includes bridges
                // that move vertically without repainting their footprint.
                var owners = GroundOwners;
                return owners == null ? _monsterRouteVersion : _monsterRouteVersion + owners.SurfaceVersion + owners.PaintVersion;
#endif
            }
        }

#if PAL3
        // Role::UpdateRenderPos uses one floor height per cell. Interpolate only
        // the visible model between cell centres, keeping the NAV position intact.
        internal float WalkingModelOffset(Vector3 position, int layer)
        {
            var grid = ToGridPosition(position, layer);
            var cell = GridCell(grid);
            if (!TryGetTile(cell, layer, out var floor) || !floor.IsWalkable() ||
                MathF.Abs(floor.GameBoxYPosition.ToUnityYPosition() - position.y) > .01f)
                return 0f;

            float Delta(Vector2Int neighbour)
            {
                if (!TryGetTile(neighbour, layer, out var tile) || !tile.IsWalkable())
                    return 0f;
                float difference = tile.GameBoxYPosition - floor.GameBoxYPosition;
                // Fade out steep drops over the next tile height. A hard cutoff
                // makes the model jump when walking parallel to a slope edge.
                float limit = MathF.Max(0f, 2f * NAV_TILE_SIZE - MathF.Abs(difference));
                return Math.Clamp(difference, -limit, limit).ToUnityYPosition();
            }

            float x = grid.x - cell.x - .5f;
            float y = grid.y - cell.y - .5f;
            var horizontal = x < 0 ? Vector2Int.left : Vector2Int.right;
            var vertical = y < 0 ? Vector2Int.down : Vector2Int.up;
            float near = Delta(cell + horizontal) * MathF.Abs(x);
            float far = UnityEngine.Mathf.Lerp(Delta(cell + vertical), Delta(cell + horizontal + vertical), MathF.Abs(x));
            return UnityEngine.Mathf.Lerp(near, far, MathF.Abs(y));
        }

        private HashSet<Vector2Int> _wallMargin;

        internal void RegisterWallMargin(Vector2Int tile) => (_wallMargin ??= new()).Add(tile);

        internal Vector3 RestoreMainActorPosition(Vector3 position, int layer, bool isPlayer)
        {
            if (layer != 0 || _layers.Length == 0 || (_wallMargin == null && (!isPlayer || _staticBarrierIds == null)))
                return position;

            var tile = GetTilePosition(position, layer);
            // Only move the leader out of a restored barrier. Hidden companions
            // must retain their scripted positions.
            if (isPlayer && _staticBarrierIds != null)
            {
                var obstacles = GetPlayerObstacles(layer);
                var aisle = new Vector2Int(tile.x, _recoveryRow);
                if (obstacles.StaticBarriers?.Contains(tile) == true && TryGetTile(aisle, layer, out var ground) &&
                    ground.IsWalkable() && !obstacles.Cells.Contains(aisle))
                    return GetWorldPosition(aisle, layer);
            }

            // Recover only cells that were walkable in saves made before the wall fix.
            if (_wallMargin == null)
                return position;

            var next = tile + Vector2Int.up;
            if (!_wallMargin.Contains(tile) || !TryGetTile(next, layer, out var floor) || !floor.IsWalkable())
                return position;

            Vector3 exit = GetWorldPosition(next, layer);
            if (MathF.Abs(exit.y - position.y) > .3f)
                return position;
            exit.x = position.x;
            return exit;
        }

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
                    if (!obstacle.Patch.BlocksMonsters(obstacle.ObjectInfo.Id))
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
            _monsterRouteVersion++;
        }
#elif PAL3A
        private Vector2Int? _recoveryTile;

        internal void RegisterExitRecovery(Vector2Int tile) => _recoveryTile = tile;

        internal Vector3 RestoreExitPosition(Vector3 position, int layer)
        {
            if (layer != 0 || _recoveryTile is not { } recoveryTile || _originalGroundTiles == null)
                return position;

            // Old saves beyond the exit can no longer walk back. Use the flight landing.
            var cell = GetTilePosition(position, layer);
            if (TryGetTile(cell, layer, out var floor) && !floor.HasGround() &&
                _originalGroundTiles[cell.y * _layers[0].Width + cell.x].IsWalkable())
                return GetWorldPosition(recoveryTile, layer);
            return position;
        }
#endif

        private readonly HashSet<SceneObjects.SceneObject> _playerBarriers = new();
        private readonly Dictionary<int, PlayerObstacles> _playerObstacles = new();

        private sealed class PlayerObstacles
        {
            internal readonly HashSet<Vector2Int> Cells = new();
            internal readonly HashSet<Vector2Int> Solid = new();
            internal readonly HashSet<Vector2Int> RockTriggers = new();
#if PAL3
            internal HashSet<Vector2Int> StaticBarriers;
            internal Predicate<Vector2Int> ExitSide;
            internal HashSet<Vector2Int> PaddedCells;
            internal HashSet<Vector2Int> OtherCells;
#endif
            internal HashSet<Vector2Int> Scenery;
            internal Dictionary<Vector2Int, int> ExitDistances;
        }

#if PAL3
        private int[] _staticBarrierIds;
        private int _recoveryRow;

        internal void RegisterStaticBarriers(int recoveryRow, params int[] objectIds)
        {
            _staticBarrierIds = objectIds;
            _recoveryRow = recoveryRow;
        }

#endif

        internal void SetPlayerBarrier(SceneObjects.SceneObject obstacle, bool active)
        {
            if (active)
            {
                active = obstacle switch
                {
#if PAL3
                    SceneObjects.FallableObstacleObject => obstacle.Patch.BlockFallenObstacle,
                    SceneObjects.StaticOrAnimatedObject => _staticBarrierIds != null &&
                        Array.IndexOf(_staticBarrierIds, obstacle.ObjectInfo.Id) >= 0,
                    SceneObjects.SpecialSwitchObject => obstacle.Patch.BlocksCrossing(obstacle.ObjectInfo, obstacle.GraphicsEffectType),
                    SceneObjects.GeneralSceneObject { UsesPaddedBarrier: true } => true,
#endif
                    SceneObjects.GeneralSceneObject general => general.UsesNavigationBarrier,
                    _ => false
                };
            }
            if (active)
            {
                if (_playerBarriers.Add(obstacle))
                    obstacle.NativeMapChanged += _playerObstacles.Clear;
            }
            else if (_playerBarriers.Remove(obstacle))
                obstacle.NativeMapChanged -= _playerObstacles.Clear;
            else
                return;
            _playerObstacles.Remove(obstacle.ObjectInfo.LayerIndex);
        }

        internal bool TryResolvePlayerStep(int layer, Vector3 start, Vector3 end, out Vector3 destination,
            Func<Vector3, bool> hasGround = null, bool playerControlled = false, SceneryExitPlan pointerExit = null)
        {
            destination = end;
            if (_playerBarriers.Count == 0)
                return true;

            var obstacles = GetPlayerObstacles(layer);
            var cells = obstacles.Cells;
            var triggers = playerControlled && obstacles.RockTriggers.Count > 0 ? obstacles.RockTriggers : null;
            if (cells.Count == 0 && triggers == null)
                return true;

            Vector2Int from = GetTilePosition(start, layer);
            Vector2Int to = GetTilePosition(end, layer);
            if (from == to)
                return true;
#if PAL3
            if (obstacles.ExitSide is { } exitSide &&
                (obstacles.PaddedCells.Contains(from) || obstacles.PaddedCells.Contains(to)))
            {
                // Only bypass the directional barrier. Other objects sharing
                // its layer must continue to block the route.
                if ((!obstacles.PaddedCells.Contains(from) && exitSide(from)) ||
                    (!obstacles.PaddedCells.Contains(to) && !exitSide(to)))
                    return false;
                cells = obstacles.OtherCells;
            }
            else
#endif
            if (cells.Contains(from))
            {
                // Old saves can start inside a footprint. Only allow steps towards
                // a nearest free NAV cell, never a shortcut through the barrier.
                if ((from - to).sqrMagnitude > 2 || !CanExitThrough(layer, obstacles, to))
                    return false;
                if (from.x != to.x && from.y != to.y &&
                    (!CanExitThrough(layer, obstacles, new Vector2Int(from.x, to.y)) ||
                     !CanExitThrough(layer, obstacles, new Vector2Int(to.x, from.y))))
                    return false;
                if (!cells.Contains(to))
                    return true;
                if (pointerExit != null && ReferenceEquals(pointerExit.Footprint, obstacles.Scenery) && obstacles.Scenery.Contains(from))
                    return CanLeaveScenery(pointerExit.Distances, from, to);
                obstacles.ExitDistances ??= BuildExitDistances(layer, obstacles, cells);
                return obstacles.Scenery?.Contains(from) == obstacles.Scenery?.Contains(to) &&
                    obstacles.ExitDistances.GetValueOrDefault(to, int.MaxValue) < obstacles.ExitDistances.GetValueOrDefault(from, int.MaxValue);
            }

            // A slow frame can skip the void beside a barrier or land on a
            // flower across a gap. A standing platform still counts as ground.
            return HasDirectRoute(layer, start, ref destination, cells, RouteTerrain.BarriersOnly,
                intermediateGround: (from - to).sqrMagnitude > 2 ? hasGround : null, stopTiles: triggers);
        }

        private PlayerObstacles GetPlayerObstacles(int layer)
        {
            if (!_playerObstacles.TryGetValue(layer, out var obstacles))
            {
                obstacles = new PlayerObstacles();
                HashSet<Vector2Int> scenery = null;
                foreach (var obstacle in _playerBarriers)
                {
                    if (obstacle.ObjectInfo.LayerIndex != layer || !obstacle.IsActivated)
                        continue;
                    if (obstacle is SceneObjects.GeneralSceneObject general)
                    {
                        if (general.GetPolyModelRenderer() is not { } renderer)
                            continue;
                        var pose = general.GetGameEntity().Transform;
#if PAL3
                        if (general.UsesPaddedBarrier)
                        {
                            var transform = (UnityEngine.Transform)pose.NativeObject;
                            AddBarrierCells(obstacles.PaddedCells ??= new(), layer, transform, renderer.GetMeshBounds(), pad: true, sealEdges: true);
                            obstacles.ExitSide ??= general.Patch.BarrierExitSide(general.ObjectInfo, GetTilePosition(transform.position, layer));
                            continue;
                        }
#endif
                        if (general.UsesNavigationBarrier)
                        {
                            var bounds = renderer.GetMeshBounds();
#if PAL3
                            if (general.Patch.BarrierPadding(general.ObjectInfo.Id) is float padding)
                                bounds.Expand(new Vector3(padding, 0f, padding));
#endif
                            CollectGeneralBarrierCells(layer, pose.Position, pose.Rotation, bounds,
                                scenery ??= new(), general.NavigationOpening);
                        }
                    }
#if PAL3
                    else if (obstacle is SceneObjects.FallableObstacleObject && obstacle.ObjectInfo.Times != 0)
                    {
                        var rect = obstacle.ObjectInfo.TileMapTriggerRect;
                        for (int x = rect.Left; x <= rect.Right; x++)
                        {
                            for (int y = rect.Top; y <= rect.Bottom; y++)
                                obstacles.RockTriggers.Add(new Vector2Int(x, y));
                        }
                    }
                    else
                    {
                        var box = obstacle.GetGameEntity().GetComponent<UnityEngine.BoxCollider>();
                        if (box == null || !box.enabled)
                            continue;

                        // In a narrow seam both tile centres can be inside neighbouring boxes.
                        // Allow old saves to move toward the nearest exit without admitting new entries.
                        var cells = obstacle is SceneObjects.StaticOrAnimatedObject
                            ? obstacles.StaticBarriers ??= new()
                            : obstacles.Cells;
                        AddBarrierCells(cells, layer, box.transform, new UnityEngine.Bounds(box.center, box.size),
                            pad: true, sealEdges: true, solid: obstacle is SceneObjects.SpecialSwitchObject && obstacle.Patch.SealsTimberRow(obstacle.ObjectInfo) ? null : obstacles.Solid);
                    }
#endif
                }
#if PAL3
                if (obstacles.StaticBarriers != null)
                    obstacles.Cells.UnionWith(obstacles.StaticBarriers);
#endif
                if (scenery?.Count > 0)
                {
                    obstacles.Scenery = AddConnectedBarriers(layer, scenery, obstacles.Cells);
                    obstacles.Cells.UnionWith(obstacles.Scenery);
                }
#if PAL3
                if (obstacles.PaddedCells != null)
                {
                    if (obstacles.ExitSide != null && obstacles.Cells.Count != 0)
                        obstacles.OtherCells = new HashSet<Vector2Int>(obstacles.Cells);
                    obstacles.Cells.UnionWith(obstacles.PaddedCells);
                }
#endif
                _playerObstacles.Add(layer, obstacles);
            }

            return obstacles;
        }

        private Dictionary<Vector2Int, int> BuildExitDistances(int layer, PlayerObstacles obstacles,
            HashSet<Vector2Int> cells, HashSet<Vector2Int> occupied = null, Vector2Int start = default)
        {
            bool Occupied(Vector2Int tile) => tile != start && occupied?.Contains(tile) == true;

            // Flood inwards from every walkable exit once, only for legacy positions.
            var distances = new Dictionary<Vector2Int, int>();
            var queue = new Queue<Vector2Int>();
            foreach (Vector2Int tile in cells)
            {
                if (Occupied(tile) || !CanExitThrough(layer, obstacles, tile))
                    continue;
                foreach (Vector2Int step in CardinalSteps)
                {
                    Vector2Int next = tile + step;
                    if (Occupied(next) || obstacles.Cells.Contains(next) || obstacles.Solid.Contains(next) || !CanWalkBetween(layer, tile, next))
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
                    // A legacy exit through scenery must not depend on cutting
                    // through an adjacent gate or a one-way flower.
                    if (!cells.Contains(next) || distances.ContainsKey(next) || Occupied(next) || obstacles.Solid.Contains(next) ||
                        obstacles.Scenery?.Contains(tile) != obstacles.Scenery?.Contains(next) || !CanWalkBetween(layer, tile, next))
                        continue;
                    distances.Add(next, distances[tile] + 1);
                    queue.Enqueue(next);
                }
            }
            return distances;
        }

        private bool CanExitThrough(int layer, PlayerObstacles obstacles, Vector2Int tile) =>
            !obstacles.Solid.Contains(tile) && TryGetTile(tile, layer, out var floor) && floor.IsWalkable();

#if PAL3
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
#if PAL3A
            if (GroundOwners?.GetClosedDoorTiles(layer) is { } doors)
                return doors;
#endif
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

#if PAL3A
        // Only the worker copy has a snapshot. A non-finite entry is a
        // closed surface, including when the underlying NAV is walkable.
        private Dictionary<Vector2Int, float> _pointerHeights;
        private int _pointerLayer;

        private bool HasPointerSurfaces(int layer) => _pointerHeights != null && _pointerLayer == layer;

        internal GameSystems.Minimap.NativeMinimapObjectMap GroundOwners
        {
            get; set;
        }
#endif

        private bool IsOpenFloor(int layer, Vector2Int position, NavTile tile, bool allowMargin = false)
        {
#if PAL3A
            if (HasPointerSurfaces(layer) && _pointerHeights.TryGetValue(position, out float height))
                return float.IsFinite(height);
            if (GroundOwners?.GetSurfacePassability(layer, position.x, position.y, tile.DistanceToNearestObstacle) is bool passable)
                return passable;
#endif
            return allowMargin ? tile.HasGround() : tile.IsWalkable();
        }

        // Ground searches and actor steps must agree on the height of a
        // live platform. Keep GetWorldPosition as the raw NAV conversion.
        private bool TryGetRouteHeight(int layer, Vector2Int position, NavTile tile, out float height)
        {
#if PAL3A
            if (HasPointerSurfaces(layer) && _pointerHeights.TryGetValue(position, out height))
                return float.IsFinite(height);
            if (GroundOwners?.GetSurfacePassability(layer, position.x, position.y, tile.DistanceToNearestObstacle) is bool passable)
            {
                height = passable ? GroundOwners.GetMovementHeight(layer, position, tile) : float.NaN;
                return passable && float.IsFinite(height);
            }
#endif
            height = tile.GameBoxYPosition.ToUnityYPosition();
            return tile.IsWalkable();
        }

        private float RouteHeight(int layer, Vector2Int position, NavTile tile)
        {
            TryGetRouteHeight(layer, position, tile, out float height);
            return height;
        }

        internal Vector3 RoutePosition(Vector2Int cell, int layer)
        {
            var position = GetWorldPosition(cell, layer);
            position.y = RouteHeight(layer, cell, GetTile(cell, layer));
            return position;
        }

        internal bool IsMonsterTileWalkable(Vector2Int tile, int layer) =>
            TryGetTile(tile, layer, out var floor) && IsOpenFloor(layer, tile, floor) && !IsMonsterBarrier(tile, layer);

        // Role::IsPointInView2 and monster detection both use Scene::CanDirectGo.
        // Sight samples tile centres. Movement checks every crossed edge separately.
        internal bool HasClearSight(int layer, Vector2Int current, Vector2Int target, bool monster)
        {
            int dx = Math.Abs(target.x - current.x);
            int dy = Math.Abs(target.y - current.y);
            int stepX = Math.Sign(target.x - current.x);
            int stepY = Math.Sign(target.y - current.y);
            int error = dx - dy;
            while (monster ? IsMonsterTileWalkable(current, layer) :
                TryGetTile(current, layer, out var tile) && tile.IsWalkable())
            {
                if (current == target)
                    return true;

                int doubled = error * 2;
                if (doubled >= -dy)
                {
                    error -= dy;
                    current.x += stepX;
                }
                if (doubled <= dx)
                {
                    error += dx;
                    current.y += stepY;
                }
            }

            return false;
        }

        internal bool HasDirectMonsterRoute(int layer, Vector3 start, Vector3 end, bool barriersOnly = false) =>
            HasDirectRoute(layer, start, ref end, GetMonsterObstacles(layer),
                barriersOnly ? RouteTerrain.BarriersOnly : RouteTerrain.Walkable,
                stepHeight: barriersOnly ? float.PositiveInfinity : SceneBase.DefaultWalkingStep);

        // Adjacent walkable cells can be on opposite sides of a cliff.
        // Block the lip farther from the leader's elevation, leaving slopes intact.
        internal void AddFormationCliffs(HashSet<Vector2Int> obstacles, int layer, Vector2Int origin,
            float range, float maxStep)
        {
            if (!TryGetTile(origin, layer, out var start) || !start.HasGround())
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

#if PAL3A
        internal bool CanTakeTeamStep(int layer, Vector3 start, Vector3 end) =>
            GroundOwners == null || HasDirectRoute(layer, start, ref end, null, RouteTerrain.SurfacesOnly);

        // The team worker reads static NAV and a shared obstacle set.
        // Capture blockers once on the main thread before spreading out.
        internal void AddClosedTeamSurfaces(int layer, HashSet<Vector2Int> obstacles)
        {
            if (GroundOwners?.CaptureSurfaceHeights(layer, _layers[layer]) is not { } surfaces)
                return;
            foreach (var surface in surfaces)
                if (!float.IsFinite(surface.Value))
                    obstacles.Add(surface.Key);
        }
#endif

        // Team steps and the team path worker both require static NAV.
        // A closed mechanism can veto that floor, but an open deck alone
        // cannot create a slot for a scripted companion.
        private bool IsFormationFloor(int layer, Vector2Int cell, NavTile floor) =>
            floor.IsWalkable() && IsOpenFloor(layer, cell, floor);

        internal bool HasDirectTeamRoute(int layer, Vector3 start, Vector3 end, HashSet<Vector2Int> obstacles) =>
            HasDirectRoute(layer, start, ref end, obstacles, RouteTerrain.Formation);

        internal bool HasDirectWalkingRoute(int layer, Vector3 start, Vector3 end) =>
            HasDirectRoute(layer, start, ref end, null, RouteTerrain.Walkable, stepHeight: SceneBase.DefaultWalkingStep);

        // A script may place the leader on the wall margin. Companions
        // must spawn on a walkable tile connected by actual ground.
        internal bool CanEnterFormation(int layer, Vector3 origin, Vector2Int cell, HashSet<Vector2Int> obstacles, float maxStep)
        {
            if (!TryGetTile(cell, layer, out var floor) || !floor.IsWalkable())
                return false;
            var entry = GetWorldPosition(cell, layer);
            return HasDirectRoute(layer, origin, ref entry, obstacles, RouteTerrain.Ground, stepHeight: maxStep);
        }

        private enum RouteTerrain
        {
            BarriersOnly,
#if PAL3A
            SurfacesOnly,
#endif
            Ground,
            Formation,
            Walkable
        }

        // A diagonal through a vertex must be legal around either side
        // of the corner, including when the same route is walked in reverse.
        internal static bool CanCrossCorner(float from, float to, float sideA, float sideB, float stepHeight) =>
            MathF.Abs(sideA - from) <= stepHeight && MathF.Abs(sideA - to) <= stepHeight &&
            MathF.Abs(sideB - from) <= stepHeight && MathF.Abs(sideB - to) <= stepHeight;

        // Some sloping paths have a single line of tile centres running
        // diagonally. Both side cells must be supported wall margins, never
        // a cliff, a single inside corner, a mechanism or empty terrain.
        internal bool IsNarrowStep(int layer, Vector2Int from, Vector2Int to, HashSet<Vector2Int> blocked = null) =>
            HasNarrowGround(layer, from, to, blocked, checkBarriers: true);

        private bool HasNarrowGround(int layer, Vector2Int from, Vector2Int to, HashSet<Vector2Int> blocked, bool checkBarriers)
        {
            if ((to - from).sqrMagnitude != 2 ||
                !TryGetTile(from, layer, out var start) || start.DistanceToNearestObstacle != 2 || !start.HasGround() ||
                !TryGetTile(to, layer, out var end) || end.DistanceToNearestObstacle != 2 || !end.HasGround())
                return false;

            var a = new Vector2Int(from.x, to.y);
            var b = new Vector2Int(to.x, from.y);
            var left = GetTile(a, layer);
            var right = GetTile(b, layer);
            if (left.DistanceToNearestObstacle != 1 || right.DistanceToNearestObstacle != 1 ||
                !left.HasGround() || !right.HasGround() ||
                checkBarriers && (!Clear(from, start) || !Clear(to, end) || !Clear(a, left) || !Clear(b, right)))
                return false;
            float low = MathF.Min(MathF.Min(left.GameBoxYPosition, right.GameBoxYPosition),
                MathF.Min(start.GameBoxYPosition, end.GameBoxYPosition));
            float high = MathF.Max(MathF.Max(left.GameBoxYPosition, right.GameBoxYPosition),
                MathF.Max(start.GameBoxYPosition, end.GameBoxYPosition));
            return high - low <= NAV_TILE_SIZE;

            bool Clear(Vector2Int cell, NavTile floor)
            {
                if (_playerBarriers.Count > 0 && GetPlayerObstacles(layer).Cells.Contains(cell))
                    return false;
#if PAL3A
                if (HasPointerSurfaces(layer) && _pointerHeights.ContainsKey(cell) ||
                    GroundOwners?.GetSurfacePassability(layer, cell.x, cell.y, floor.DistanceToNearestObstacle) != null)
                    return false;
#endif
                return blocked?.Contains(cell) != true;
            }
        }

        private bool HasDirectRoute(int layer, Vector3 start, ref Vector3 end, HashSet<Vector2Int> obstacles, RouteTerrain terrain,
            Func<Vector3, bool> intermediateGround = null, HashSet<Vector2Int> stopTiles = null,
            float stepHeight = float.PositiveInfinity)
        {
            var trace = TraceTiles(layer, start, end);
            if (!IsWalkable(trace.Cell) || !IsWalkable(trace.Target))
                return false;
            float previousY = start.y;
            while (trace.Cell != trace.Target)
            {
                var before = trace.Cell;
                trace.Advance(out var corner);
                var current = trace.Cell;
                if (corner is { } sides && (!IsWalkable(sides.A) || !IsWalkable(sides.B)) &&
                    (terrain != RouteTerrain.Walkable || !IsNarrowStep(layer, before, current, obstacles)))
                    return false;
                if (!IsWalkable(current) || (intermediateGround != null && current != trace.Target &&
                    !intermediateGround(GetWorldPosition(current, layer))))
                    return false;
                if (float.IsFinite(stepHeight))
                {
                    float y = RouteHeight(layer, current, GetTile(current, layer));
                    if (MathF.Abs(y - previousY) > stepHeight)
                        return false;
                    if (corner is { } edges && !CanCrossCorner(previousY, y,
                        RouteHeight(layer, edges.A, GetTile(edges.A, layer)),
                        RouteHeight(layer, edges.B, GetTile(edges.B, layer)), stepHeight))
                        return false;
                    previousY = y;
                }

                // Only the final player tile sends a trigger notification. Stop
                // inside the first crossed trigger, along the actual input ray.
                if (current != trace.Target && stopTiles != null && stopTiles.Contains(current))
                {
                    end = Vector3.Lerp(start, end, trace.Midpoint);
                    return true;
                }
            }
            return true;

            bool IsWalkable(Vector2Int position)
            {
                if (obstacles?.Contains(position) == true)
                    return false;
                if (terrain == RouteTerrain.BarriersOnly)
                    return true;
                if (!TryGetTile(position, layer, out var floor))
                    return false;
#if PAL3A
                if (terrain == RouteTerrain.SurfacesOnly)
                    return GroundOwners?.GetSurfacePassability(layer, position.x, position.y, floor.DistanceToNearestObstacle) != false;
#endif
                if (terrain == RouteTerrain.Formation)
                    return IsFormationFloor(layer, position, floor);
                return IsOpenFloor(layer, position, floor, allowMargin: terrain == RouteTerrain.Ground);
            }
        }

        internal void AddActorClearance(int layer, Vector3 center, float radius, HashSet<Vector2Int> obstacles)
        {
            // Compare cell centers in NAV coordinates so the world-axis conversion
            // is done only once per actor, on the main thread.
            Vector2 origin = ToGridPosition(center, layer) - Vector2.one * .5f;
            float range = radius / NAV_TILE_SIZE.ToUnityDistance();
            int left = Math.Max(0, (int)MathF.Ceiling(origin.x - range));
            int top = Math.Max(0, (int)MathF.Ceiling(origin.y - range));
            int right = Math.Min(_layers[layer].Width - 1, (int)MathF.Floor(origin.x + range));
            int bottom = Math.Min(_layers[layer].Height - 1, (int)MathF.Floor(origin.y + range));
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    if ((new Vector2(x, y) - origin).sqrMagnitude < range * range)
                        obstacles.Add(new Vector2Int(x, y));
                }
            }
        }

        internal Vector2 ToGridPosition(Vector3 world, int layer)
        {
            var minimum = _layers[layer].GameBoxMinWorldPosition;
            var point = world.ToGameBoxPosition();
            return new Vector2((point.X - minimum.X) / NAV_TILE_SIZE, (point.Z - minimum.Z) / NAV_TILE_SIZE);
        }

        // World2Tile truncates toward zero. The first cell spans (-1, 1)
        // on each axis, including on routes that cross the map boundary.
        private static Vector2Int GridCell(Vector2 grid) => new((int)grid.x, (int)grid.y);

        internal TileTrace TraceTiles(int layer, Vector3 start, Vector3 end) =>
            new(ToGridPosition(start, layer), ToGridPosition(end, layer));

        // Traverse grid boundaries in ray order without allocating a list.
        // The midpoint is measured along the part of the ray inside this cell.
        internal struct TileTrace
        {
            private readonly Vector2Int _step;
            private readonly (double X, double Y) _interval;
            private readonly double _cornerTolerance;
            private (double X, double Y) _crossing;
            private double _entry;
            private Vector2Int _cell;

            internal readonly Vector2Int Target;

            internal readonly Vector2Int Cell => _cell;

            internal readonly float Midpoint => (float)((_entry + Math.Min(_crossing.X, _crossing.Y)) * .5);

            internal TileTrace(Vector2 start, Vector2 end)
            {
                _cell = GridCell(start);
                Target = GridCell(end);
                double dx = (double)end.x - start.x;
                double dy = (double)end.y - start.y;
                _step = new Vector2Int(Math.Sign(dx), Math.Sign(dy));
                _interval = (1d / Math.Abs(dx), 1d / Math.Abs(dy));
                // Allow 0.0001 tile for world-to-grid rounding at a vertex.
                // Scale by the faster axis so long rays get no extra slack.
                _cornerTolerance = .0001 * Math.Min(_interval.X, _interval.Y);
                _entry = 0;
                _crossing = (FirstCrossing(start.x, _cell.x, _step.x, dx),
                    FirstCrossing(start.y, _cell.y, _step.y, dy));

                static double FirstCrossing(double origin, int tile, int step, double distance)
                {
                    if (step == 0)
                        return double.PositiveInfinity;
                    int boundary = tile;
                    if (tile == 0 || Math.Sign(tile) == step)
                        boundary += step;
                    return (boundary - origin) / distance;
                }
            }

            // At a vertex both axes advance together. Report the two
            // side tiles that would otherwise be skipped by every caller.
            internal void Advance(out (Vector2Int A, Vector2Int B)? corner)
            {
                bool crossX = _cell.x != Target.x && (_cell.y == Target.y || _crossing.X <= _crossing.Y + _cornerTolerance);
                bool crossY = _cell.y != Target.y && (_cell.x == Target.x || _crossing.Y <= _crossing.X + _cornerTolerance);
                corner = crossX && crossY
                    ? (new Vector2Int(_cell.x + _step.x, _cell.y), new Vector2Int(_cell.x, _cell.y + _step.y))
                    : null;
                _entry = crossX && crossY ? Math.Max(_crossing.X, _crossing.Y) : Math.Min(_crossing.X, _crossing.Y);
                if (crossX)
                {
                    _cell.x += _step.x;
                    _crossing.X += _cell.x == 0 ? 2d * _interval.X : _interval.X;
                }
                if (crossY)
                {
                    _cell.y += _step.y;
                    _crossing.Y += _cell.y == 0 ? 2d * _interval.Y : _interval.Y;
                }
            }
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

        public Vector2Int GetTilePosition(Vector3 position, int layerIndex) =>
            GridCell(ToGridPosition(position, layerIndex));

        // An inaccessible bank or the space behind a counter can still support a
        // stationary NPC. Sample the NAV face at the exact authored XZ, including
        // on handhelds where the scene has no navigation mesh colliders.
        internal float StationaryNpcHeight(int layer, GameBoxVector3 position, float tileHeight)
        {
            if (_meshData == null || (uint)layer >= (uint)_meshData.Length)
                return position.Y;

            var vertices = _meshData[layer].GameBoxVertices;
            var indices = _meshData[layer].GameBoxTriangles;
            if (vertices == null || indices == null)
                return position.Y;

            // A zero SCN height can be a placeholder. The blocked tile still
            // identifies the raised floor at the Shidong inn, above a second slab.
            float referenceHeight = position.Y == 0f ? tileHeight : position.Y;
            float height = position.Y;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                var a = vertices[indices[i]];
                var ab = vertices[indices[i + 1]] - a;
                var ac = vertices[indices[i + 2]] - a;
                float area = ab.X * ac.Z - ab.Z * ac.X;
                if (MathF.Abs(area) < .0001f)
                    continue;

                var offset = position - a;
                float u = (offset.X * ac.Z - offset.Z * ac.X) / area;
                float v = (ab.X * offset.Z - ab.Z * offset.X) / area;
                if (u < 0 || v < 0 || u + v > 1)
                    continue;

                // At the Zhenjiang bank a second NAV face lies on the riverbed.
                float y = a.Y + ab.Y * u + ac.Y * v;
                float distance = MathF.Abs(y - referenceHeight);
                if (distance < nearest)
                {
                    height = y;
                    nearest = distance;
                }
            }
            return height;
        }

        internal int GetStaticObjectLayer(Vector3 position, int authoredLayer)
        {
            // Some SCN objects retain a layer from a different room layout.
            // Only use this for static anchors. Preserve the authored layer unless
            // another layer has ground directly under the object.
            if (_layers.Length == 1)
                return 0;
            if (authoredLayer >= 0 && authoredLayer < _layers.Length &&
                TryGetTile(position, authoredLayer, out var original) && original.HasGround())
                return authoredLayer;

            for (int layer = 0; layer < _layers.Length; layer++)
            {
                if (layer != authoredLayer && TryGetTile(position, layer, out var floor) && floor.HasGround() &&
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

        private int PortalAt(Vector3 position, int layer)
        {
            var tile = GetTilePosition(position, layer);
            var portals = _layers[layer].Portals;
            if (portals == null)
                return -1;

            for (int i = 0; i < portals.Length; i++)
            {
                var rect = portals[i];
                if ((rect.Left != 0 || rect.Right != 0) && rect.IsPointInsideRect(tile.x, tile.y))
                    return i;
            }
            return -1;
        }

        public bool IsPositionInsidePortalArea(Vector3 position, int layerIndex) => PortalAt(position, layerIndex) >= 0;

        internal int FindPortal(int layer, Vector3 position, out Vector3 approach, out Vector3 landing, int? returnPortal = null)
        {
            // Role::PathToLayer ranks pairs by their source midpoint. Some
            // midpoints are on the wall margin, but the same doorway has a
            // usable side. Never enlarge the authored rectangle or radius.
            approach = position;
            landing = default;
            if (_layers.Length != 2 || _layers[layer].Portals is not { } portals)
                return -1;

            var start = GetTilePosition(position, layer);
            // The range applies to a new crossing. A returning monster
            // already knows which staircase it used and may now be farther away.
            int best = returnPortal.HasValue ? int.MaxValue : 33;
            int nearest = -1;
            for (int i = 0; i < portals.Length; i++)
            {
                if (returnPortal.HasValue && returnPortal != i)
                    continue;
                var rect = portals[i];
                if (rect.Left == 0 && rect.Right == 0)
                    continue;

                var center = new Vector2Int((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2);
                int distance = (center - start).sqrMagnitude;
                if (distance >= best)
                    continue;

                int offset = int.MaxValue;
                for (int y = rect.Top; y <= rect.Bottom; y++)
                {
                    for (int x = rect.Left; x <= rect.Right; x++)
                    {
                        var cell = new Vector2Int(x, y);
                        int delta = (cell - center).sqrMagnitude;
                        if (delta >= offset || !TryGetTile(cell, layer, out var floor) || !IsOpenFloor(layer, cell, floor))
                            continue;

                        var source = RoutePosition(cell, layer);
                        if (!TryProjectPortal(layer, source, i, out var destination))
                            continue;

                        best = distance;
                        nearest = i;
                        approach = source;
                        landing = destination;
                        offset = delta;
                    }
                }
            }
            return nearest;
        }

        internal bool TryGetPortalLanding(int layer, Vector3 position, Vector3 forward, out Vector3 landing,
            int? requestedPortal = null)
        {
            if (!TryProjectPortal(layer, position, requestedPortal ?? PortalAt(position, layer), out landing))
                return false;

            var offset = landing - position;
            offset.y = 0f;
            return Vector3.Dot(offset.normalized, forward) > .3f;
        }

        internal bool HasPortalPair(int index)
        {
            return _layers.Length == 2 && index >= 0 && Exists(_layers[0]) && Exists(_layers[1]);

            bool Exists(NavLayer layer)
            {
                if (layer.Portals == null || index >= layer.Portals.Length)
                    return false;
                var rect = layer.Portals[index];
                return (rect.Left != 0 || rect.Right != 0) && rect.Left <= rect.Right && rect.Top <= rect.Bottom &&
                    rect.Right >= 0 && rect.Bottom >= 0 && rect.Left < layer.Width && rect.Top < layer.Height;
            }
        }

        internal bool TryProjectPortal(int layer, Vector3 position, int index, out Vector3 landing)
        {
            landing = default;
            if (!HasPortalPair(index))
                return false;
            var cell = GetTilePosition(position, layer);
            if (!_layers[layer].Portals[index].IsPointInsideRect(cell.x, cell.y))
                return false;

            // Role::UpdateLayer pairs inclusive rectangles by index. The floors
            // use different world origins, so project before clamping.
            int other = 1 - layer;
            var rect = _layers[other].Portals[index];
            var projected = GetTilePosition(position, other);
            var tile = new Vector2Int(Math.Clamp(projected.x, rect.Left, rect.Right),
                Math.Clamp(projected.y, rect.Top, rect.Bottom));
            if (!TryGetTile(tile, other, out var floor) || !IsOpenFloor(other, tile, floor))
                return false;
            if (_playerBarriers.Count != 0 && GetPlayerObstacles(other).Cells.Contains(tile))
                return false;
            landing = RoutePosition(tile, other);
            const float maxDistance = 6f * NAV_TILE_SIZE / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            return (landing - position).sqrMagnitude < maxDistance * maxDistance;
        }

        // Synchronous ground searches reuse storage within this scene. A zero
        // byte is unseen, 1..8 records the step from the parent, 255 the root.
        private byte[] _groundSteps;
        private Queue<Vector2Int> _groundFrontier;
        private List<Vector3> _monsterBends;

        internal bool CanLeavePatrolMargin(int layer, Vector3 from, Vector3 to)
        {
            if (!TryGetTile(from, layer, out var start) || start.DistanceToNearestObstacle != 1 || !start.HasGround())
                return false;
            var origin = GetTilePosition(from, layer);
            var entry = GetTilePosition(to, layer);
            return (entry - origin).sqrMagnitude == 1 && !IsMonsterBarrier(origin, layer) &&
                IsMonsterTileWalkable(entry, layer) && MathF.Abs(to.y - from.y) <= SceneBase.DefaultWalkingStep;
        }

        internal void BuildPatrolApproach(int layer, Vector3 from, Vector3 to, Queue<Vector3> route)
        {
            if (!TryGetTile(from, layer, out var start) || start.DistanceToNearestObstacle != 1 || !start.HasGround())
            {
                BuildMonsterRoute(layer, from, to, route);
                return;
            }

            // Older saves can leave a pursuing monster one cell outside the walkable area.
            // Require a level, adjacent exit and a complete route from there before moving.
            route.Clear();
            var origin = GetTilePosition(from, layer);
            foreach (var step in CardinalSteps)
            {
                var cell = origin + step;
                if (!TryGetTile(cell, layer, out _))
                    continue;
                var entry = GetWorldPosition(cell, layer);
                if (!CanLeavePatrolMargin(layer, from, entry))
                    continue;
                BuildMonsterRoute(layer, entry, to, route, includeStart: true);
                if (route.Count > 0)
                    return;
            }
        }

        internal void BuildMonsterRoute(int layer, Vector3 from, Vector3 to, Queue<Vector3> route,
            bool includeStart = false, float searchRange = float.PositiveInfinity)
        {
            route.Clear();
            var blocked = GetMonsterObstacles(layer);
            if (blocked.Contains(GetTilePosition(from, layer)))
                return;

            var bends = _monsterBends ??= new List<Vector3>();
            bends.Clear();
            // Allow a cell at each end for off-center endpoints. This bounds
            // the search only. The caller still checks the smoothed 3D route.
            int span = float.IsPositiveInfinity(searchRange) ? int.MaxValue :
                (int)MathF.Ceiling(searchRange / NAV_TILE_SIZE.ToUnityDistance()) + 2;
            if (!AppendGroundRoute(layer, from, to, SceneBase.DefaultWalkingStep, blocked, bends, searchSpan: span))
                return;

            if (includeStart)
                route.Enqueue(from);

            // Skip unnecessary turns only when the whole shortcut is safe.
            // The queued waypoints belong to this monster, not the shared search.
            for (int i = 0; i < bends.Count; i++)
            {
                if (i + 1 < bends.Count && HasDirectMonsterRoute(layer, from, bends[i + 1]))
                    continue;
                from = bends[i];
                route.Enqueue(from);
            }
        }

        internal bool AppendStairRoute(int layer, Vector3 from, Vector3 to, float stepHeight, List<Vector3> path)
        {
            var obstacles = _playerBarriers.Count == 0 ? null : GetPlayerObstacles(layer);
            var exits = SceneryExitDistances(layer, GetTilePosition(from, layer), obstacles);
            return AppendGroundRoute(layer, from, to, stepHeight, obstacles?.Cells, path, exits: exits);
        }

        // Capture only immutable NAV arrays and the current blockers. The
        // worker owns its search buffers and never reads live scene objects.
        internal Tilemap CapturePointerMap(int layer, HashSet<Vector2Int> obstacles, Vector2Int? start = null)
        {
            var snapshot = new Tilemap(new NavFile(_layers, null));
            if (_playerBarriers.Count != 0)
            {
                var barriers = GetPlayerObstacles(layer);
                if (start.HasValue && SceneryExitDistances(layer, start.Value, barriers, obstacles) is { } distances)
                    snapshot.PointerExit = new SceneryExitPlan(barriers.Scenery, distances);
                obstacles.UnionWith(barriers.Cells);
            }
#if PAL3A
            snapshot._pointerLayer = layer;
            snapshot._pointerHeights = GroundOwners?.CaptureSurfaceHeights(layer, _layers[layer]);
#endif
            return snapshot;
        }

        internal Vector2Int[] FindDoorRoute(Vector2Int from, List<Vector2Int> entrances, int layer,
            HashSet<Vector2Int> obstacles, CancellationToken cancellationToken)
        {
            foreach (var tile in entrances)
            {
                if (!obstacles.Contains(tile) && TryGetTile(tile, layer, out var floor) &&
                    TryGetRouteHeight(layer, tile, floor, out _))
                    return FindPointerRoute(from, tile, layer, obstacles, cancellationToken, entrances);
            }
            return Array.Empty<Vector2Int>();
        }

        internal Vector2Int[] FindPointerRoute(Vector2Int from, Vector2Int to, int layer,
            HashSet<Vector2Int> obstacles, CancellationToken cancellationToken, List<Vector2Int> alternatives = null)
        {
            // Theta* explicitly opens its goal. A door, unlike the nearest
            // interaction point, has not yet passed the occupancy check.
            if (cancellationToken.IsCancellationRequested || obstacles.Contains(to) ||
                !IsTilePositionInsideTileMap(from, layer) || !IsTilePositionInsideTileMap(to, layer))
                return Array.Empty<Vector2Int>();
            // Static line smoothing cannot follow a one-way exit or see a raised deck.
            bool smooth = PointerExit == null;
#if PAL3A
            smooth &= !HasPointerSurfaces(layer);
#endif
            if (smooth)
            {
                var path = FindPathToTilePositionThreadSafe(from, to, layer, obstacles, requireReachable: true);
                if (cancellationToken.IsCancellationRequested)
                    return Array.Empty<Vector2Int>();
                // Theta* works in two dimensions. Two standable tiles can
                // still be separated by a cliff, even at an exact corner.
                if (path.Length > 0 && CanWalkSegments())
                    return path;

                bool CanWalkSegments()
                {
                    var previous = RoutePosition(from, layer);
                    foreach (var cell in path)
                    {
                        var next = RoutePosition(cell, layer);
                        if (!HasDirectRoute(layer, previous, ref next, obstacles, RouteTerrain.Walkable,
                            stepHeight: SceneBase.DefaultWalkingStep))
                            return false;
                        previous = next;
                    }
                    return true;
                }
            }

            // Strict Theta* cannot connect two banks joined only by supported
            // diagonal steps. Use the same ground edges as a tap on the floor.
            var bends = new List<Vector3>();
            bool TryRoute() => AppendGroundRoute(layer, RoutePosition(from, layer), RoutePosition(to, layer),
                SceneBase.DefaultWalkingStep, obstacles, bends, cancellationToken, alternatives, PointerExit?.Distances);

            if (!TryRoute() && (cancellationToken.IsCancellationRequested || !TryAlternateSceneryExit(layer, from) || !TryRoute()))
                return Array.Empty<Vector2Int>();
            var result = new Vector2Int[bends.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = GetTilePosition(bends[i], layer);
            return result;
        }

        private static Vector2Int GroundStep(int index) => index < CardinalSteps.Length
            ? CardinalSteps[index] : NarrowSteps[index - CardinalSteps.Length];

        private bool AppendGroundRoute(int layer, Vector3 from, Vector3 to, float stepHeight,
            HashSet<Vector2Int> blocked, List<Vector3> path, CancellationToken cancellationToken = default,
            List<Vector2Int> alternatives = null, Dictionary<Vector2Int, int> exits = null, int searchSpan = int.MaxValue)
        {
            var start = GetTilePosition(from, layer);
            var end = GetTilePosition(to, layer);
            if (blocked?.Contains(end) == true || !TryGetTile(end, layer, out var target) ||
                !TryGetRouteHeight(layer, end, target, out to.y) || !TryGetTile(start, layer, out var origin) ||
                !TryGetRouteHeight(layer, start, origin, out float startY) || MathF.Abs(startY - from.y) > stepHeight)
                return false;
            if (HasDirectRoute(layer, from, ref to, blocked, RouteTerrain.Walkable, stepHeight: stepHeight))
            {
                if (path.Count == 0 || path[^1] != to)
                    path.Add(to);
                return true;
            }

            // A two-dimensional shortcut can cut straight across a cliff.
            // Search only the connected floor, checking height on every edge.
            var nav = _layers[layer];
            int Index(Vector2Int cell) => cell.x + cell.y * nav.Width;

            if (_groundSteps == null || _groundSteps.Length < nav.Tiles.Length)
                _groundSteps = new byte[nav.Tiles.Length];
            else
                Array.Clear(_groundSteps, 0, nav.Tiles.Length);
            _groundFrontier ??= new Queue<Vector2Int>();
            _groundFrontier.Clear();
            _groundSteps[Index(start)] = byte.MaxValue;
            _groundFrontier.Enqueue(start);
            while (_groundSteps[Index(end)] == 0)
            {
                if (cancellationToken.IsCancellationRequested)
                    return false;
                if (_groundFrontier.Count == 0)
                {
                    // The preferred entrance can be clear but cut off. The completed
                    // search already contains all reachable cells and their parents.
                    if (alternatives == null)
                        return false;
                    foreach (var candidate in alternatives)
                    {
                        if (!IsTilePositionInsideTileMap(candidate, layer) || _groundSteps[Index(candidate)] == 0 ||
                            blocked.Contains(candidate))
                            continue;
                        end = candidate;
                        to = RoutePosition(end, layer);
                        break;
                    }
                    if (_groundSteps[Index(end)] == 0)
                        return false;
                    break;
                }
                var cell = _groundFrontier.Dequeue();
                // On either axis the trip via this cell costs at least
                // |(cell - start) + (cell - end)| tiles, even with diagonals.
                if (searchSpan != int.MaxValue && (Math.Abs(2 * cell.x - start.x - end.x) > searchSpan ||
                    Math.Abs(2 * cell.y - start.y - end.y) > searchSpan))
                    continue;
                float y = RouteHeight(layer, cell, nav.Tiles[Index(cell)]);
                int count = CardinalSteps.Length + (nav.Tiles[Index(cell)].DistanceToNearestObstacle == 2 ? NarrowSteps.Length : 0);
                for (int i = 0; i < count; i++)
                {
                    var adjacent = cell + GroundStep(i);
                    if (!IsTilePositionInsideTileMap(adjacent, layer) || _groundSteps[Index(adjacent)] != 0 ||
                        blocked?.Contains(adjacent) == true && !CanLeaveScenery(exits, cell, adjacent))
                        continue;
                    var floor = nav.Tiles[Index(adjacent)];
                    if (!TryGetRouteHeight(layer, adjacent, floor, out float nextY) || MathF.Abs(nextY - y) > stepHeight ||
                        i >= CardinalSteps.Length && !IsNarrowStep(layer, cell, adjacent, blocked))
                        continue;
                    _groundSteps[Index(adjacent)] = (byte)(i + 1);
                    _groundFrontier.Enqueue(adjacent);
                }
            }

            // Emit the bends in traversal order. Keep the exact destination
            // as the final waypoint even if it is off the centre of its tile.
            int offset = path.Count;
            var direction = Vector2Int.zero;
            for (var cell = end; cell != start;)
            {
                var step = GroundStep(_groundSteps[Index(cell)] - 1);
                if (step != direction || exits?.ContainsKey(cell - step) == true)
                    path.Add(RoutePosition(cell, layer));
                direction = step;
                cell -= step;
            }
            path.Reverse(offset, path.Count - offset);

            if (path.Count == 0 || path[^1] != to)
                path.Add(to);
            return true;
        }

        public Vector2Int[] FindPathToTilePositionThreadSafe(Vector2Int from,
            Vector2Int to,
            int layerIndex,
            HashSet<Vector2Int> obstacles,
            bool requireReachable = false,
            bool[] walkability = null,
            bool allowNearbyDestination = false)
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
                    if (allowNearbyDestination)
                        return FindNearbyScriptPath(from, to, layerIndex, obstacles, walkability);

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

        // A script can aim inside scenery. Keep the existing adjacent-tile preference,
        // then approach the prop on connected floor without crossing a wall or another actor.
        private Vector2Int[] FindNearbyScriptPath(Vector2Int from, Vector2Int target, int layer,
            HashSet<Vector2Int> obstacles, bool[] walkability)
        {
            const int radius = 3;
            var candidates = new List<Vector2Int>();
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    var cell = target + new Vector2Int(x, y);
                    if (obstacles.Contains(cell) || !TryGetTile(cell, layer, out var tile))
                        continue;
                    if (walkability == null ? tile.IsWalkable() : walkability[cell.x + cell.y * _layers[layer].Width])
                        candidates.Add(cell);
                }
            }

            foreach (var cell in candidates.OrderBy(p => (p - target).sqrMagnitude).ThenBy(p => (p - from).sqrMagnitude))
            {
                if (cell == from)
                    return new[] { from };

                var path = FindPathToTilePositionThreadSafe(from, cell, layer, obstacles,
                    requireReachable: true, walkability: walkability);
                if (path.Length > 0)
                    return path;
            }
            return Array.Empty<Vector2Int>();
        }

        internal HashSet<Vector2Int> GetReachableFormationTiles(Vector2Int origin, Vector2Int center,
            int layer, float maxWorldDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken = default,
            bool includeNarrowSteps = false, bool checkStepHeight = false)
        {
            var reachable = new HashSet<Vector2Int>();
            if (!TryGetTile(origin, layer, out NavTile start) || !CanVisit(origin, start, null))
                return reachable;

            bool CanVisit(Vector2Int cell, NavTile floor, float? previousY)
            {
                if (checkStepHeight)
                    return TryGetRouteHeight(layer, cell, floor, out float height) &&
                        (!previousY.HasValue || MathF.Abs(height - previousY.Value) <= SceneBase.DefaultWalkingStep);
                return IsFormationFloor(layer, cell, floor);
            }

            int radius = (int)MathF.Ceiling(maxWorldDistance / NAV_TILE_SIZE.ToUnityDistance());
            var queue = new Queue<Vector2Int>();
            reachable.Add(origin);
            queue.Enqueue(origin);

            // Formations still require both cardinal sides to be open.
            // Pointer movement also follows supported narrow diagonals.
            while (queue.Count > 0)
            {
                if (cancellationToken.IsCancellationRequested)
                    return new HashSet<Vector2Int>();
                Vector2Int tile = queue.Dequeue();
                var floor = GetTile(tile, layer);
                float? previousY = checkStepHeight ? RouteHeight(layer, tile, floor) : null;
                int count = CardinalSteps.Length;
                if (includeNarrowSteps && floor.DistanceToNearestObstacle == 2)
                    count += NarrowSteps.Length;
                for (int i = 0; i < count; i++)
                {
                    Vector2Int next = tile + GroundStep(i);
                    if (Math.Abs(next.x - center.x) > radius || Math.Abs(next.y - center.y) > radius ||
                        reachable.Contains(next) || obstacles.Contains(next) && !CanExploreSceneryExit(layer, tile, next) ||
                        !TryGetTile(next, layer, out NavTile nextTile) ||
                        !CanVisit(next, nextTile, previousY) ||
                        i >= CardinalSteps.Length && !IsNarrowStep(layer, tile, next, obstacles))
                        continue;

                    reachable.Add(next);
                    queue.Enqueue(next);
                }
            }

            if (PointerExit != null)
                // A completely enclosed start has no distance entry either.
                reachable.ExceptWith(PointerExit.Footprint);
            return reachable;
        }

        // Manual recovery may search the entire layer. A falling obstacle
        // must only displace an occupant to a nearby safe cell.
        internal bool TryFindRecovery(Vector3 position, int layer, float stepHeight, HashSet<Vector2Int> occupied,
            Func<Vector3, bool> blocked, Func<Vector2Int, bool> unsafeLanding, out Vector2Int destination, out bool stuck,
            float maxDistance = float.PositiveInfinity)
        {
            destination = default;
            stuck = true;
            if (layer < 0 || layer >= GetLayerCount())
                return false;

            var nav = GetLayer(layer);
            if (nav.Width <= 0 || nav.Height <= 0)
                return false;
            var origin = GetTilePosition(position, layer);
            bool inside = IsTilePositionInsideTileMap(origin, layer);

            var barriers = _playerBarriers.Count == 0 ? null : GetPlayerObstacles(layer).Cells;
            bool Passable(Vector2Int cell, float height, float tolerance)
            {
                if (barriers?.Contains(cell) == true)
                    return false;
                return TryGetTile(cell, layer, out var tile) && tile.IsWalkable() &&
                    MathF.Abs(tile.GameBoxYPosition.ToUnityYPosition() - height) <= tolerance;
            }

            bool HasNarrowExit(Vector2Int cell, bool checkActors)
            {
                foreach (var diagonal in NarrowSteps)
                {
                    var exit = cell + diagonal;
                    if ((!checkActors || !occupied.Contains(exit)) && IsNarrowStep(layer, cell, exit) &&
                        !blocked(GetWorldPosition(exit, layer)))
                        return true;
                }
                return false;
            }

            // A wall can hide a one-cell-wide strip of NAV. Sliding along
            // that strip is not an exit. Only reject sealed straight strips
            // of margin cells, never a bend, stair, trigger or mechanism.
            bool IsSealedStrip(Vector2Int cell, bool checkActors)
            {
                if (GetTile(cell, layer).DistanceToNearestObstacle != 2)
                    return false;

                Vector2Int axis = Vector2Int.zero;
                foreach (var step in CardinalSteps)
                {
                    var current = cell;
                    while (TryGetTile(current + step, layer, out var floor) && floor.IsWalkable())
                    {
                        if (axis == Vector2Int.zero)
                            axis = step;
                        current += step;
                        var side = new Vector2Int(axis.y, axis.x);
                        if (floor.DistanceToNearestObstacle != 2 || step == side || step == -side ||
                            TryGetTile(current + side, layer, out var left) && left.IsWalkable() ||
                            TryGetTile(current - side, layer, out var right) && right.IsWalkable() ||
                            unsafeLanding(current) || PortalAt(GetWorldPosition(current, layer), layer) >= 0 ||
                            HasNarrowExit(current, checkActors))
                            return false;
                    }
                }
                return axis != Vector2Int.zero && !unsafeLanding(cell);
            }

            float size = NAV_TILE_SIZE.ToUnityDistance();
            bool HasExit(Vector2Int cell, float height, bool checkActors)
            {
                if (HasNarrowExit(cell, checkActors))
                    return true;
                if (IsSealedStrip(cell, checkActors))
                    return false;
                Vector3 center = GetWorldPosition(cell, layer);
                foreach (var step in CardinalSteps)
                {
                    var next = cell + step;
                    if (!Passable(next, height, stepHeight) || checkActors && occupied.Contains(next))
                        continue;

                    // A rotated chest can overlap the centre of the only exit
                    // while leaving room for the capsule along one side.
                    Vector3 exit = GetWorldPosition(next, layer);
                    Vector3 edge = (center + exit) * .5f;
                    if (!blocked(exit) && !blocked(edge))
                        return true;

                    Vector3 side = new Vector3(step.y, 0f, step.x) * (size * .5f - .01f);
                    if (ClearLane(side) || ClearLane(-side))
                        return true;

                    bool ClearLane(Vector3 offset) =>
                        !blocked(center + offset) && !blocked(edge + offset) && !blocked(exit + offset);
                }
                return false;
            }

            // A moving NPC or an event trigger alone must not authorize a warp.
            if (inside && Passable(origin, position.y, stepHeight) && !blocked(position) &&
                (HasExit(origin, position.y, false) || IsPositionInsidePortalArea(position, layer)))
            {
                stuck = false;
                return false;
            }

            Vector2Int closest = origin;
            float limitSquared = maxDistance * maxDistance;
            float best = float.PositiveInfinity;
            // Start at the nearest edge for an off-map save. A solid can
            // also overlap the player's feet but leave this tile's centre free.
            if (!inside)
                origin = new Vector2Int(Math.Clamp(origin.x, 0, nav.Width - 1), Math.Clamp(origin.y, 0, nav.Height - 1));
            Consider(origin);

            for (int radius = 1; radius < Math.Max(nav.Width, nav.Height); radius++)
            {
                for (int i = -radius; i < radius; i++)
                {
                    Consider(new Vector2Int(origin.x + i, origin.y - radius));
                    Consider(new Vector2Int(origin.x + radius, origin.y + i));
                    Consider(new Vector2Int(origin.x - i, origin.y + radius));
                    Consider(new Vector2Int(origin.x - radius, origin.y - i));
                }
                // Even at the edge of the origin tile the next ring's nearest
                // centre is at least this far away.
                float minimum = (radius + .5f) * size;
                if (minimum > maxDistance || best <= minimum * minimum)
                    break;
            }
            if (!float.IsFinite(best))
                return false;

            destination = closest;
            return true;

            // Automatic displacement can cross the new object's footprint,
            // but must stay on the underlying walkway, even at a bend.
            bool HasFloorTo(Vector3 world)
            {
                var trace = TraceTiles(layer, position, world);
                while (trace.Cell != trace.Target)
                {
                    trace.Advance(out var corner);
                    if (!Passable(trace.Cell, position.y, size) ||
                        corner is { } sides && (!Passable(sides.A, position.y, size) || !Passable(sides.B, position.y, size)))
                        return false;
                }
                return true;
            }

            void Consider(Vector2Int cell)
            {
                if (!Passable(cell, position.y, size) || occupied.Contains(cell))
                    return;

                var world = GetWorldPosition(cell, layer);
                float distance = (world - position).sqrMagnitude;
                if (distance > limitSquared || distance >= best || IsPositionInsidePortalArea(world, layer) ||
                    float.IsFinite(maxDistance) && !HasFloorTo(world) || blocked(world) || !HasExit(cell, world.y, true) || unsafeLanding(cell))
                    return;
                best = distance;
                closest = cell;
            }
        }

        internal bool TryGetWalkableEdge(Vector3 position, int layerIndex, out Vector3 recovered)
        {
            // Stay on the near side of even a one-tile wall. Preserve the coordinate
            // along the wall and step just inside the adjacent tile to avoid rounding.
            float halfTile = NAV_TILE_SIZE.ToUnityDistance() * 0.5f;
            float inset = halfTile - 0.01f;
            float limitSquared = halfTile * halfTile;
            float bestSquared = limitSquared;
            var barriers = _playerBarriers.Count == 0 ? null : GetPlayerObstacles(layerIndex).Cells;
            bool bestBlocked = false;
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
                    if (squared >= limitSquared)
                        continue;

                    // Prefer an open foothold, but keep the nearest covered tile
                    // as a fallback for old saves with no other way back onto NAV.
                    bool blocked = barriers?.Contains(neighbor) == true;
                    if (found && (blocked == bestBlocked ? squared >= bestSquared : blocked))
                        continue;

                    bestBlocked = blocked;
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
            _monsterRouteVersion++;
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
