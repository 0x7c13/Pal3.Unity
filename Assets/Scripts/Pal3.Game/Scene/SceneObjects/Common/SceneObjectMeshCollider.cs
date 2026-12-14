// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System.Collections.Generic;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;

    public sealed class SceneObjectMeshCollider : GameEntityScript
    {
        private BoxCollider _collider;
        private Vector3 _maxSize = Vector3.positiveInfinity;
        private Vector3 _boundsSizeOffset;

        private bool _initialized;

        protected override void OnEnableGameEntity()
        {
            if (!_initialized)
            {
                UpdateBounds();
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

        // Limit the solid base independently of the animated mesh and interaction bounds.
        internal void LimitFootprint(float width, float depth)
        {
            _maxSize = new Vector3(width, float.PositiveInfinity, depth);
            UpdateBounds();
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
            _collider.size = Vector3.Min(bounds.size + _boundsSizeOffset, _maxSize);
        }
    }
}