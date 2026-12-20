// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene
{
    using System;
    using System.Collections.Generic;
    using Engine.Extensions;
    using UnityEngine;

    public sealed partial class Tilemap
    {
        // Sweep the player's upright centre line through the local POL bounds.
        // Projecting the box onto XZ would block floors above or below the prop.
        internal void CollectGeneralBarrierCells(int layer, Vector3 position, Quaternion rotation, Bounds bounds,
            HashSet<Vector2Int> cells, Vector2Int? opening = null)
        {
            const float footClearance = .3f;
            const float shoulderHeight = 1.4f;
            var inverse = Quaternion.Inverse(rotation);
            var up = inverse * Vector3.up;
            var extents = bounds.extents;
            float Project(Vector3 axis) =>
                Mathf.Abs(axis.x) * extents.x + Mathf.Abs(axis.y) * extents.y + Mathf.Abs(axis.z) * extents.z;

            // A thin local slab can be a wall after pitch or roll.
            if (2f * Project(up) <= footClearance)
                return;

            // Only scan the rotated box's footprint. A tall or narrow model
            // need not scan a square as wide as its space diagonal.
            var center = ToGridPosition(position + rotation * bounds.center, layer);
            var half = new Vector2(Project(inverse * Vector3.right), Project(inverse * Vector3.forward)) / NAV_TILE_SIZE.ToUnityDistance();
            var min = GridCell(center - half);
            var max = GridCell(center + half);
            var nav = _layers[layer];
            for (int y = Math.Max(0, min.y); y <= Math.Min(nav.Height - 1, max.y); y++)
            {
                for (int x = Math.Max(0, min.x); x <= Math.Min(nav.Width - 1, max.x); x++)
                {
                    var tile = new Vector2Int(x, y);
                    if (tile == opening || !nav.Tiles[x + y * nav.Width].IsWalkable())
                        continue;
                    Vector3 foot = inverse * (GetWorldPosition(tile, layer) - position) + up * footClearance;
                    if (bounds.Contains(foot) || bounds.IntersectRay(new Ray(foot, up), out float distance) &&
                        distance >= 0f && distance < shoulderHeight - footClearance)
                        cells.Add(tile);
                }
            }
        }

        // A decorative POL can cover an entire narrow path. Only add a connected
        // footprint if its neighbours still reach each other without crossing it.
        // Check the union first so two adjacent objects cannot seal a gap together.
        internal HashSet<Vector2Int> AddConnectedBarriers(int layer, HashSet<Vector2Int> candidates, HashSet<Vector2Int> blocked)
        {
            candidates.ExceptWith(blocked);
            var accepted = new HashSet<Vector2Int>();
            var visited = new HashSet<Vector2Int>();
            var footprint = new List<Vector2Int>();
            var boundary = new HashSet<Vector2Int>();
            var detour = new HashSet<Vector2Int>();
            var queue = new Queue<Vector2Int>();
            foreach (var seed in candidates)
            {
                if (!visited.Add(seed))
                    continue;

                footprint.Clear();
                boundary.Clear();
                footprint.Add(seed);
                bool narrow = false;
                var start = new Vector2Int(int.MaxValue, int.MaxValue);
                for (int index = 0; index < footprint.Count; index++)
                {
                    var tile = footprint[index];
                    if (GetTile(tile, layer).DistanceToNearestObstacle == 2)
                    {
                        foreach (var diagonal in NarrowSteps)
                            narrow |= HasNarrowGround(layer, tile, tile + diagonal, null, checkBarriers: false);
                    }
                    foreach (var step in CardinalSteps)
                    {
                        var next = tile + step;
                        if (blocked.Contains(next) || !CanWalkBetween(layer, tile, next))
                            continue;
                        if (!candidates.Contains(next))
                        {
                            boundary.Add(next);
                            if (next.x < start.x || next.x == start.x && next.y < start.y)
                                start = next;
                        }
                        else if (visited.Add(next))
                            footprint.Add(next);
                    }
                }

                // No free neighbour means an old save could never walk out.
                if (narrow || boundary.Count == 0)
                    continue;
                detour.Clear();
                queue.Clear();
                detour.Add(start);
                queue.Enqueue(start);
                // Fail open if connectivity requires a long search. A route via a
                // distant corner is not a safe replacement for a local crossing.
                while (queue.Count > 0 && detour.Count <= 512)
                {
                    var tile = queue.Dequeue();
                    boundary.Remove(tile);
                    if (boundary.Count == 0)
                    {
                        accepted.UnionWith(footprint);
                        break;
                    }
                    foreach (var step in CardinalSteps)
                    {
                        var next = tile + step;
                        if (!candidates.Contains(next) && !blocked.Contains(next) && CanWalkBetween(layer, tile, next) && detour.Add(next))
                            queue.Enqueue(next);
                    }
                }
            }
            return accepted;
        }

        // The route search and live steps must agree when an NPC occupies
        // the nearest exit. Retain only the exit data, not the worker map.
        internal sealed class SceneryExitPlan
        {
            internal readonly HashSet<Vector2Int> Footprint;
            internal readonly Dictionary<Vector2Int, int> Distances;

            internal SceneryExitPlan(HashSet<Vector2Int> footprint, Dictionary<Vector2Int, int> distances)
            {
                Footprint = footprint;
                Distances = distances;
            }
        }

        internal SceneryExitPlan PointerExit
        {
            get; private set;
        }

        private Dictionary<Vector2Int, int> SceneryExitDistances(int layer, Vector2Int start, PlayerObstacles obstacles,
            HashSet<Vector2Int> occupied = null)
        {
            if (obstacles?.Scenery?.Contains(start) != true)
                return null;

            // Flood from available exits, not from the entire static boundary.
            return BuildExitDistances(layer, obstacles, obstacles.Scenery, occupied, start);
        }

        // Compare approach points beyond every usable exit in one flood.
        // A dead end can be inside the search radius but outside pickup range.
        // Only explore within the starting footprint, never back into it.
        private bool CanExploreSceneryExit(int layer, Vector2Int from, Vector2Int next) =>
            PointerExit != null && (from - next).sqrMagnitude == 1 &&
            PointerExit.Distances.ContainsKey(from) && PointerExit.Distances.ContainsKey(next) &&
            CanWalkBetween(layer, from, next);

        // An NPC can cut off the floor beyond the closest opening. Only after
        // that route fails, let the pointer search fan out from the old save.
        // The original field already excludes occupied cells and solid gates.
        private bool TryAlternateSceneryExit(int layer, Vector2Int start)
        {
            if (PointerExit == null || !PointerExit.Distances.ContainsKey(start))
                return false;

            var eligible = PointerExit.Distances;
            var remaining = new Dictionary<Vector2Int, int> { [start] = eligible.Count };
            var queue = new Queue<Vector2Int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var step in CardinalSteps)
                {
                    var next = cell + step;
                    if (!eligible.ContainsKey(next) || remaining.ContainsKey(next) || !CanWalkBetween(layer, cell, next))
                        continue;
                    remaining.Add(next, remaining[cell] - 1);
                    queue.Enqueue(next);
                }
            }
            if (remaining.Count == 1)
                return false;

            PointerExit = new SceneryExitPlan(PointerExit.Footprint, remaining);
            return true;
        }

        // Both plans only permit one-way cardinal steps inside the footprint.
        // Once outside, the player cannot re-enter it.
        private static bool CanLeaveScenery(Dictionary<Vector2Int, int> exits, Vector2Int from, Vector2Int next) =>
            exits != null && exits.TryGetValue(from, out int distance) && exits.TryGetValue(next, out int remaining) &&
            remaining == distance - 1 && (from - next).sqrMagnitude == 1;

        private bool CanWalkBetween(int layer, Vector2Int from, Vector2Int to) =>
            TryGetTile(to, layer, out var floor) && floor.IsWalkable() &&
            MathF.Abs(GetTile(from, layer).GameBoxYPosition - floor.GameBoxYPosition) <=
                SceneBase.DefaultWalkingStep * UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
    }
}
