// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System.Collections.Generic;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Renderer;
    using UnityEngine;

    public sealed class SceneObjectMeshCollider : GameEntityScript
    {
        private BoxCollider _collider;
        private Vector3 _boundsSizeOffset;
        private int? _switchLayer;

        private bool _initialized;

        protected override void OnEnableGameEntity()
        {
            if (!_initialized)
            {
                UpdateBounds();
                if (_switchLayer is int layer)
                    FitSwitchBase(layer);
            }
        }

        protected override void OnDisableGameEntity()
        {
            if (_collider != null)
            {
                _collider.Destroy();
                _collider = null;
            }
        }

        /// <summary>
        /// Init with a size offset.
        /// Note: This method is not required to be called.
        /// </summary>
        /// <param name="sizeOffset">A size offset to the bounds based on model</param>
        public void Init(Vector3 sizeOffset)
        {
            _boundsSizeOffset = sizeOffset;
            UpdateBounds();
            _initialized = true;
        }

        // The animated handle can extend far beyond the pedestal. Leave
        // the first walkable row beside walls clear for the player capsule.
        // Only ordinary controls opt in, never gates or sliding puzzle pieces.
        internal void FitSwitchBase(int layer)
        {
            _switchLayer = layer;
            var map = ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene()?.GetTilemap();
            if (map == null || layer < 0 || layer >= map.GetLayerCount() || _collider == null)
                return;

            var pose = _collider.transform;
            var center = pose.TransformPoint(_collider.center);
            var scale = pose.lossyScale;
            Vector3 half = Vector3.Scale(_collider.size * .5f,
                new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            if (half.x <= 0 || half.z <= 0)
                return;

            const float clearance = FORMATION_RADIUS + .05f;
            float cellSize = 12f.ToUnityDistance();
            float radius = new Vector2(half.x, half.z).magnitude + clearance;
            int range = Mathf.CeilToInt(radius / cellSize);
            var origin = map.GetTilePosition(center, layer);
            var inverse = Quaternion.Inverse(pose.rotation);
            var limit = half;
            for (int y = origin.y - range; y <= origin.y + range; y++)
            {
                for (int x = origin.x - range; x <= origin.x + range; x++)
                {
                    var cell = new Vector2Int(x, y);
                    if (!map.TryGetTile(cell, layer, out var floor) || !floor.IsWalkable() ||
                        floor.DistanceToNearestObstacle != 2)
                        continue;

                    var point = map.GetWorldPosition(cell, layer);
                    var local = inverse * (point + Vector3.up * FORMATION_RADIUS - center);
                    float dx = Mathf.Abs(local.x);
                    float dz = Mathf.Abs(local.z);
                    if (Mathf.Abs(local.y) > half.y + clearance || Mathf.Max(dx, dz) < cellSize ||
                        dx >= half.x + clearance || dz >= half.z + clearance || !TouchesWall(cell))
                        continue;

                    // Clip the axis that retains the greater fraction of the base.
                    if ((dx - clearance) * half.z >= (dz - clearance) * half.x)
                        limit.x = Mathf.Min(limit.x, dx - clearance);
                    else
                        limit.z = Mathf.Min(limit.z, dz - clearance);
                }
            }

            // Keep a solid central post even on very narrow ledges.
            float post = cellSize / 6f;
            limit.x = Mathf.Min(half.x, Mathf.Max(post, limit.x));
            limit.z = Mathf.Min(half.z, Mathf.Max(post, limit.z));
            _collider.size = Vector3.Scale(_collider.size, new Vector3(limit.x / half.x, 1f, limit.z / half.z));

            bool TouchesWall(Vector2Int cell)
            {
                for (int y = -1; y <= 1; y++)
                {
                    for (int x = -1; x <= 1; x++)
                    {
                        if (!map.TryGetTile(cell + new Vector2Int(x, y), layer, out var tile) ||
                            tile.DistanceToNearestObstacle < 2)
                            return true;
                    }
                }
                return false;
            }
        }

        private const float FORMATION_RADIUS = .5f;

        // The exact offsets used by TeamOpen can approach a box more closely
        // than the centres of the NAV cells along the same segment.
        internal bool BlocksFormationRoute(Vector3 start, Vector3 end)
        {
            Transform pose = _collider.transform;
            Vector3 scale = pose.lossyScale;
            Bounds local = new(_collider.center, _collider.size);
            local.Expand(2f * FORMATION_RADIUS * new Vector3(1f / Mathf.Abs(scale.x),
                1f / Mathf.Abs(scale.y), 1f / Mathf.Abs(scale.z)));
            Vector3 offset = Vector3.up * FORMATION_RADIUS;
            Vector3 from = pose.InverseTransformPoint(start + offset);
            Vector3 to = pose.InverseTransformPoint(end + offset);
            Vector3 delta = to - from;
            return local.Contains(to) || (delta.sqrMagnitude > 0f &&
                local.IntersectRay(new Ray(from, delta), out float hit) && hit <= delta.magnitude);
        }

        internal bool AddFormationObstacles(Tilemap map, HashSet<Vector2Int> obstacles, int layer,
            Vector3 origin, float range)
        {
            if (_collider == null || !_collider.enabled || _collider.isTrigger)
                return false;

            Bounds bounds = _collider.bounds;
            bounds.Expand(FORMATION_RADIUS * 2f);
            if (bounds.SqrDistance(origin) > range * range)
                return false;

            // GameBox X runs opposite to Unity X. Clamp the scan to the team vicinity.
            Vector3 extent = Vector3.one * range;
            Vector2Int a = map.GetTilePosition(Vector3.Max(bounds.min, origin - extent), layer);
            Vector2Int b = map.GetTilePosition(Vector3.Min(bounds.max, origin + extent), layer);
            for (int y = a.y; y <= b.y; y++)
            {
                for (int x = b.x; x <= a.x; x++)
                {
                    var tile = new Vector2Int(x, y);
                    if (!map.TryGetTile(tile, layer, out var floor) || !floor.IsWalkable())
                        continue;
                    Vector3 point = map.GetWorldPosition(tile, layer) + Vector3.up * FORMATION_RADIUS;
                    if ((point - _collider.ClosestPoint(point)).sqrMagnitude < FORMATION_RADIUS * FORMATION_RADIUS)
                        obstacles.Add(tile);
                }
            }
            return true;
        }

        // A toppled prop may recede from its base. Keep the remaining solid
        // part without extending into the route the player just took.
        internal void ClipToBounds(Bounds bounds)
        {
            Bounds current = new(_collider.center, _collider.size);
            Vector3 min = Vector3.Max(current.min, bounds.min);
            Vector3 max = Vector3.Min(current.max, bounds.max);
            if (max.x <= min.x || max.y <= min.y || max.z <= min.z)
            {
                _collider.enabled = false;
                return;
            }

            _collider.center = (min + max) * .5f;
            _collider.size = max - min;
        }

        // Disable the owned collider immediately before deferred component
        // destruction, so a native cango change does not block for one frame.
        internal void DisableNativeCollision()
        {
            if (_collider != null)
                _collider.enabled = false;
            enabled = false;
        }

        private void UpdateBounds()
        {
            Bounds bounds;

            if (GameEntity.GetComponent<CvdModelRenderer>() is { } cvdModelRenderer)
            {
                bounds = cvdModelRenderer.GetMeshBounds();
            }
            else if (GameEntity.GetComponent<PolyModelRenderer>() is { } polyModelRenderer)
            {
                bounds = polyModelRenderer.GetMeshBounds();
            }
            else if (GameEntity.GetComponent<Effect.PoisonFogEffect>() != null)
            {
                bounds = Effect.PoisonFogEffect.CollisionBounds;
            }
            else if (GameEntity.GetComponent<Effect.SavingPointEffect>() != null)
            {
                bounds = Effect.SavingPointEffect.CollisionBounds;
            }
            else
            {
                return;
            }

            if (_collider == null)
            {
                _collider = GameEntity.AddComponent<BoxCollider>();
            }

            _collider.center = bounds.center;
            _collider.size = bounds.size + _boundsSizeOffset;
        }
    }
}