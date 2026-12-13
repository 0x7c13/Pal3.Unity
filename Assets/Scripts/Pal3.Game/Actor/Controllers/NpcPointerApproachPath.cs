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
    using UnityEngine;

    internal static class NpcPointerApproachPath
    {
        // Retired searches must not accumulate full-map workers on rapid clicks.
        private static readonly SemaphoreSlim SearchGate = new(1, 1);

        internal static async Task<Vector2Int[]> FindPathAsync(Tilemap map, int layer, Vector2Int from,
            Vector3 target, float maxDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken,
            Vector2Int? doorTile = null, Bounds? landing = null)
        {
            try
            {
                await SearchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    return await Task.Run(() => doorTile is { } tile
                        ? map.FindPathToTilePositionThreadSafe(from, tile, layer, obstacles, requireReachable: true)
                        : FindPath(map, layer, from, target, maxDistance, obstacles, cancellationToken, landing),
                        cancellationToken).ConfigureAwait(false);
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

        internal static Vector2Int[] FindPath(Tilemap map, int layer, Vector2Int from, Vector3 target,
            float maxDistance, HashSet<Vector2Int> obstacles, CancellationToken cancellationToken = default,
            Bounds? landing = null)
        {
            if (cancellationToken.IsCancellationRequested || layer < 0 || layer >= map.GetLayerCount() ||
                !float.IsFinite(maxDistance) || maxDistance < 0)
                return Array.Empty<Vector2Int>();
            var nav = map.GetLayer(layer);
            Vector3 step = map.GetWorldPosition(Vector2Int.right, layer) - map.GetWorldPosition(Vector2Int.zero, layer);
            step.y = 0;
            float extent = Math.Max(nav.Width, nav.Height) * step.magnitude;
            var reachable = map.GetReachableFormationTiles(from, from, layer, extent, obstacles, cancellationToken);
            Vector2Int? endpoint = null;
            float nearest = landing.HasValue ? float.PositiveInfinity : maxDistance * maxDistance;
            foreach (Vector2Int candidate in reachable)
            {
                if (cancellationToken.IsCancellationRequested)
                    return Array.Empty<Vector2Int>();
                var position = map.GetWorldPosition(candidate, layer);
                if (landing is { } bounds && !bounds.Contains(position))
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
            return map.FindPathToTilePositionThreadSafe(from, endpoint.Value, layer, obstacles, requireReachable: true);
        }
    }
}
