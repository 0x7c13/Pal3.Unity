// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Scene;
    using Scene.SceneObjects.Common;
    using UnityEngine;

    internal static class NpcPointerApproachPath
    {
        // Retired searches must not accumulate full-map workers on rapid clicks.
        private static readonly SemaphoreSlim SearchGate = new(1, 1);

        internal static async Task<Vector2Int[]> FindPathAsync(Tilemap map, int layer, Vector2Int from,
            Vector3 target, float maxDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken,
            List<Vector2Int> doorTiles = null, Bounds? landing = null)
        {
            try
            {
                await SearchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    return await Task.Run(() => FindPath(map, layer, from, target, maxDistance, obstacles,
                        cancellationToken, landing, doorTiles), cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    SearchGate.Release();
                }
            }
            catch (OperationCanceledException)
            {
                return Array.Empty<Vector2Int>();
            }
        }

        private static bool CanBoard(Bounds deck, Vector3 position)
        {
            // The actor can step onto a lift from just outside its edge.
            // Keep the vertical step limit separate from the horizontal gap.
            var offset = position - deck.center;
            var extent = deck.extents;
            if (MathF.Abs(offset.y) > extent.y)
                return false;

            float dx = MathF.Max(0f, MathF.Abs(offset.x) - extent.x);
            float dz = MathF.Max(0f, MathF.Abs(offset.z) - extent.z);
            const float tolerance = StandingPlatformController.StandingTolerance;
            return dx * dx + dz * dz < tolerance * tolerance;
        }

        internal static Vector2Int[] FindPath(Tilemap map, int layer, Vector2Int from, Vector3 target,
            float maxDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken = default,
            Bounds? landing = null, List<Vector2Int> doorTiles = null)
        {
            if (cancellationToken.IsCancellationRequested || layer < 0 || layer >= map.GetLayerCount() ||
                doorTiles == null && (!float.IsFinite(maxDistance) || maxDistance < 0))
                return Array.Empty<Vector2Int>();

            return doorTiles != null
                ? map.FindDoorRoute(from, doorTiles, layer, obstacles, cancellationToken)
                : FindApproach(map, layer, from, target, maxDistance, obstacles, cancellationToken, landing);
        }

        private static Vector2Int[] FindApproach(Tilemap map, int layer, Vector2Int from, Vector3 target,
            float maxDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken, Bounds? landing)
        {
            var nav = map.GetLayer(layer);
            Vector3 step = map.GetWorldPosition(Vector2Int.right, layer) - map.GetWorldPosition(Vector2Int.zero, layer);
            step.y = 0;
            float extent = Math.Max(nav.Width, nav.Height) * step.magnitude;
            var reachable = map.GetReachableFormationTiles(from, from, layer, extent, obstacles, cancellationToken,
                includeNarrowSteps: !landing.HasValue, checkStepHeight: true);
            Vector2Int? endpoint = null;
            float nearest = landing.HasValue ? float.PositiveInfinity : maxDistance * maxDistance;
            foreach (Vector2Int candidate in reachable)
            {
                if (cancellationToken.IsCancellationRequested)
                    return Array.Empty<Vector2Int>();
                var position = map.RoutePosition(candidate, layer);
                if (landing is { } bounds && !CanBoard(bounds, position))
                    continue;
                float distance = (position - (landing?.center ?? target)).sqrMagnitude;
                if (distance > nearest)
                    continue;
                nearest = distance;
                endpoint = candidate;
            }
            if (!endpoint.HasValue || cancellationToken.IsCancellationRequested)
                return Array.Empty<Vector2Int>();
            if (endpoint.Value == from)
                return new[] { from };
            // A counter or an unwalkable NPC tile can still have a reachable
            // approach point. Never use the permissive direct-goal fallback.
            return map.FindPointerRoute(from, endpoint.Value, layer, obstacles, cancellationToken);
        }
    }
}
