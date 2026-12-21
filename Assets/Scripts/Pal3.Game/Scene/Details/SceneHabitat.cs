// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using Core.DataReader.Pol;
    using Engine.Extensions;
    using UnityEngine;

    internal sealed partial class SceneScatter
    {
        private void PopulateHabitat(PolFile file, ScenePackRule rule, int layer, ScenePlacements.Emit emit)
        {
            var table = rule.table.Find(_info);
            var fringe = rule.feature == SceneFeature.Borders;
            var litter = rule.feature == SceneFeature.Litter;
            if (fringe && table.ContainsValue("rim"))
            {
                PopulateRims(file, table, layer, emit);
            }
            if (rule.feature == SceneFeature.Understory && table.ContainsValue("tree"))
            {
                PopulateRoots(file, table, layer, emit);
            }
            var walls = new Dictionary<Vector2Int, List<(Vector3 point, Vector3 normal, float top)>>();
            var canopy = new Dictionary<Vector3Int, bool>();
            var seed = 7381 + layer + (int)rule.feature * 337;
            foreach (char c in _info.CityName + _info.Model)
            {
                seed = unchecked(seed * 31 + c);
            }
            var random = new System.Random(seed);
            float Next() => (float)random.NextDouble();
            Vector2Int Key(Vector3 p) => new(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z));
            void Index(Vector3 a, Vector3 b, Vector3 c, string type, bool solid)
            {
                if (litter && type is "tree" or "pine")
                {
                    Vector3 q = (a + b + c) / 3;
                    canopy[Vector3Int.FloorToInt(q / 3)] = type == "pine";
                }
                if (!fringe || !solid || type != null)
                {
                    return;
                }
                var n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < .64f || Mathf.Abs(n.normalized.y) > .25f)
                {
                    return;
                }
                if (a.y > c.y)
                    (a, c) = (c, a);
                if (b.y > c.y)
                    (b, c) = (c, b);
                if (c.y - Mathf.Max(a.y, b.y) < .76f || Mathf.Abs(a.y - b.y) > .74f)
                {
                    return;
                }
                n.y = 0;
                n.Normalize();
                int steps = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a, b) * 6), 1, 256);
                for (int i = 0; i <= steps; i++)
                {
                    var q = Vector3.Lerp(a, b, (float)i / steps);
                    var key = Key(q);
                    if (!walls.TryGetValue(key, out var list))
                    {
                        walls.Add(key, list = new());
                    }
                    if (list.Count < 48)
                        list.Add((q, n, c.y));
                }
            }
            bool NearWall(Vector3 q, out float angle, out float distance)
            {
                angle = 0;
                distance = .62f;
                var center = Key(q);
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                    {
                        if (!walls.TryGetValue(center + new Vector2Int(i, j), out var list))
                            continue;
                        foreach (var (point, n, top) in list)
                        {
                            var delta = point - q;
                            if (delta.y > .18f || delta.y < -1.15f || top - q.y < .62f)
                                continue;
                            delta.y = 0;
                            float d = delta.magnitude;
                            float side = Vector3.Dot(n, delta);
                            if (d >= distance || Mathf.Abs(side) < .07f || Mathf.Abs(side) < d * .72f)
                                continue;
                            distance = d;
                            angle = Mathf.Atan2(n.x, n.z) * Mathf.Rad2Deg + (side < 0 ? 180 : 0);
                        }
                    }
                return distance < .62f;
            }
            var occupied = new HashSet<Vector2Int>();
            int budget = fringe ? 700 : litter ? 950 : 310;
            int attempts = 0;
            for (int pass = fringe || litter ? 0 : 1; pass < 2; pass++)
                foreach (var node in file.Meshes)
                    foreach (var part in node.Textures)
                    {
                        var names = part.Material.TextureFileNames;
                        if (names.Length == 0 || string.IsNullOrEmpty(names[^1]))
                            continue;
                        table.TryGetValue(names[^1], out string type);
                        if (pass == 1 && type != "grass" && !(fringe && type == "verge"))
                            continue;
                        var indices = part.GameBoxTriangles;
                        var pos = node.VertexInfo.GameBoxPositions;
                        for (int i = 0; i < indices.Length; i += 3)
                        {
                            var a = pos[indices[i]].ToUnityPosition();
                            var b = pos[indices[i + 1]].ToUnityPosition();
                            var c = pos[indices[i + 2]].ToUnityPosition();
                            if (pass == 0)
                            {
                                Index(a, b, c, type, part.BlendFlag == Core.Primitives.GameBoxBlendFlag.Opaque);
                                continue;
                            }
                            var n = Vector3.Cross(c - a, b - a);
                            if (n.y <= 0 || n.normalized.y < .966f)
                                continue;
                            int samples = Mathf.Min(2304, Mathf.FloorToInt(n.y * (fringe ? 2.6f : litter ? .19f : .09f) + Next()));
                            for (int j = 0; j < samples; j++)
                            {
                                if (++attempts > 180000 || budget <= 0)
                                    return;
                                var q = Vector3.Lerp(a, Vector3.Lerp(b, c, Next()), Mathf.Sqrt(Next()));
                                float patch = Mathf.PerlinNoise(q.x * .31f + 14, q.z * .31f + 39);
                                if (patch < (fringe ? .35f : .49f))
                                    continue;
                                string name;
                                float yaw = Next() * 360, scale = .74f + Next() * .51f;
                                if (fringe)
                                {
                                    if (!NearWall(q, out yaw, out float d) || !Clear(q, layer, true))
                                        continue;
                                    bool blocked = false;
                                    foreach (var obj in _objects)
                                    {
                                        if ((obj - q).sqrMagnitude < 4)
                                        {
                                            blocked = true;
                                            break;
                                        }
                                    }
                                    if (blocked)
                                        continue;
                                    if (type == "verge")
                                    {
                                        // No upright vines next to a threshold. Low rosettes only grow
                                        // in the obstacle margin on surveyed soil, never in a travel lane.
                                        if (d > .53f || !_map.TryGetTile(q, layer, out var tile) || tile.DistanceToNearestObstacle > 2)
                                            continue;
                                        name = d < .23f && Next() < .37f ? "Runner" : "Fringe";
                                        scale *= name == "Runner" ? .91f : 1.28f;
                                    }
                                    else
                                    {
                                        name = d < .31f && Next() < .86f ? "Runner" : "Fringe";
                                    }
                                }
                                else if (litter)
                                {
                                    bool found = false, pine = false;
                                    var key = Vector3Int.FloorToInt(q / 3);
                                    for (int y = 1; y <= 4 && !found; y++)
                                        found = canopy.TryGetValue(key + Vector3Int.up * y, out pine);
                                    if (!found || !Suitable(q, layer))
                                        continue;
                                    name = Next() < .14f ? "Twig" : pine ? "Needle" : "Dry";
                                }
                                else
                                {
                                    if (!Suitable(q, layer) || patch < .56f)
                                        continue;
                                    name = Next() < .24f ? "Cap" : patch > .68f ? "Shrub" : "Fern";
                                }
                                if (!occupied.Add(Key(q * (fringe ? 2.6f : litter ? 2 : .76f))))
                                    continue;
                                emit(name + random.Next(3), q + n.normalized * (litter ? .009f : -.012f), scale, yaw, .84f + .22f * Next(), n.normalized);
                                budget--;
                            }
                        }
                    }
        }
    }
}
