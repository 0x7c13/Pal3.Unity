// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using UnityEngine;
    using Random = System.Random;

    // NAV can label paths as grass. Check the actual POL material and face as well.
    internal sealed partial class SceneScatter
    {
        private static readonly string[] Grasses = { "Sward0", "Sward1", "Sward2", "Sward3", "Sward4", "Sward5", "Sward6", "Sward7" };
        private static readonly string[] Flowers = { "Bloom0", "Bloom1", "Bloom2", "Bloom3", "Bloom4", "Bloom5", "Bloom6" };
        private readonly Tilemap _map;
        private readonly Vector3[] _objects;
        private readonly ScnSceneInfo _info;

        internal SceneScatter(Tilemap map, ScnFile scene)
        {
            _scene = scene;
            _info = scene.SceneInfo;
            _map = map;
            _objects = Array.ConvertAll(scene.ObjectInfos, item => item.GameBoxPosition.ToUnityPosition());
        }

        private bool Clear(Vector3 point, int layer, bool boundary = false)
        {
            if (!_map.TryGetTile(point, layer, out var tile) || !(boundary ? tile.HasGround() : tile.IsWalkable()) ||
                tile.FloorType is not (FloorType.Grass or FloorType.Plant or FloorType.Default or FloorType.Soil or FloorType.Mud) ||
                Mathf.Abs(point.y - tile.GameBoxYPosition.ToUnityYPosition()) > .23f)
            {
                return false;
            }
            for (int i = 0; i < _map.GetLayerCount(); i++)
            {
                if (i != layer && _map.TryGetTile(point, i, out var other) && other.HasGround() &&
                    Mathf.Abs(point.y - other.GameBoxYPosition.ToUnityYPosition()) < 1.5f)
                {
                    return false;
                }
            }
            return true;
        }

        private bool Suitable(Vector3 point, int layer)
        {
            if (!Clear(point, layer) || !Clear(point + Vector3.left * .55f, layer) ||
                !Clear(point + Vector3.right * .55f, layer) || !Clear(point + Vector3.forward * .55f, layer) ||
                !Clear(point + Vector3.back * .55f, layer))
            {
                return false;
            }
            foreach (var obj in _objects)
            {
                if ((obj - point).sqrMagnitude < 5)
                {
                    return false;
                }
            }
            return true;
        }

        internal void Populate(PolFile file, ScenePackPlan.Winner source, int layer, ScenePlacements.Emit add)
        {
            if (_info.SceneType == SceneType.InDoor)
            {
                return;
            }
            var rule = source.Rule;
            if (rule.table != null)
            {
                PopulateHabitat(file, rule, layer, add);
                return;
            }
            if (rule.feature == SceneFeature.Stones)
            {
                PopulateStones(file, rule, layer, add);
                return;
            }
            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string prefix = $"{GameConstants.AppName}/{_info.CityName}/{_info.Model}/";
            // Only the offline baker can distinguish paths from grass on mixed UV atlases.
            foreach (var material in rule.fallbackSurfaces ?? rule.surfaces ?? source.Pack.Rules.grassSurfaces)
            {
                if (material.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    allowed.Add(material[prefix.Length..]);
                }
            }
            if (allowed.Count == 0)
            {
                return;
            }
            int seed = rule.seed ^ layer;
            foreach (char c in prefix.ToLowerInvariant())
            {
                seed = unchecked(seed * 31 + c);
            }
            var sample = new Random(seed);
            var reservoir = new Random(seed ^ 7919);
            bool flowers = rule.feature == SceneFeature.Flowers;
            // Older kits only contain the original three variants of each kind.
            bool varied = Array.TrueForAll(flowers ? Flowers : Grasses, source.Pack.Models.Kit.ContainsKey);
            var points = new List<(Vector3 Position, Vector3 Normal, float Rank)>();
            // Use the same candidates at every density. Higher settings fill in the gaps.
            var rank = new Random(seed ^ 419);
            var palette = new Random(seed ^ 2411);
            int seen = 0;
            int limit = (flowers ? 3000 : varied ? 42000 : 18000) / _map.GetLayerCount();
            float frequency = flowers ? .75f : varied ? 5.8f : 3f;
            float Next() => (float)sample.NextDouble();

            foreach (var mesh in file.Meshes)
            {
                foreach (var part in mesh.Textures)
                {
                    string[] names = part.Material.TextureFileNames;
                    if (names.Length == 0 || !allowed.Contains(names[^1]))
                    {
                        continue;
                    }
                    var indices = part.GameBoxTriangles;
                    var vertices = mesh.VertexInfo.GameBoxPositions;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        var a = vertices[indices[i]].ToUnityPosition();
                        var u = vertices[indices[i + 2]].ToUnityPosition() - a;
                        var v = vertices[indices[i + 1]].ToUnityPosition() - a;
                        var normal = Vector3.Cross(u, v);
                        if (normal.y <= 0 || normal.y < .95f * normal.magnitude)
                        {
                            continue;
                        }
                        int count = Mathf.Min(varied ? 16384 : 8192, Mathf.FloorToInt(normal.y * frequency + Next()));
                        var up = normal.normalized;
                        for (int j = 0; j < count; j++)
                        {
                            var p = a + Vector3.Lerp(u, v, Next()) * Mathf.Sqrt(Next());
                            float patch = Mathf.PerlinNoise(p.x * .38f + 31, p.z * .38f + 12);
                            if ((!varied && patch < (flowers ? .45f : .36f)) || !Suitable(p, layer))
                            {
                                continue;
                            }
                            float priority = (float)rank.NextDouble();
                            if (varied)
                            {
                                // Shallow gaps for short grass, stronger grouping for blooms.
                                float cover = Mathf.SmoothStep(0, 1, (patch - .22f) * 2.15f);
                                priority /= flowers ? .15f + 1.45f * cover : .55f + .61f * cover;
                            }
                            var candidate = (p, up, priority);
                            // Reservoir sampling keeps dense scenes from filling the budget on the first mesh.
                            if (++seen <= limit)
                            {
                                points.Add(candidate);
                            }
                            else
                            {
                                int slot = reservoir.Next(seen);
                                if (slot < limit)
                                {
                                    points[slot] = candidate;
                                }
                            }
                        }
                    }
                }
            }
            // Estimate the boundary from valid roots only. A neighboring road or cliff
            // reduces the height and density inside the grass, never expanding its footprint.
            float cell = Mathf.Clamp(.72f * Mathf.Sqrt(seen / (float)limit), .72f, 1.3f);
            var footprint = new HashSet<Vector2Int>();
            Vector2Int Cell(float x, float z) => new(Mathf.FloorToInt(x / cell), Mathf.FloorToInt(z / cell));
            if (varied && !flowers)
            {
                foreach (var point in points)
                {
                    footprint.Add(Cell(point.Position.x, point.Position.z));
                }
            }

            float Edge(Vector3 p, float radius)
            {
                int gaps = 0;
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if ((dx != 0 || dz != 0) && !footprint.Contains(Cell(p.x + dx * radius, p.z + dz * radius)))
                        {
                            gaps++;
                        }
                    }
                }
                return Mathf.Clamp01(gaps * .24f);
            }

            float Variation() => (float)palette.NextDouble();
            foreach (var (p, normal, priority) in points)
            {
                float kind = Variation();
                float size = Variation();
                float yaw = Variation() * 360;
                float tone = Variation();
                if (priority * 3 >= rule.density)
                {
                    continue;
                }
                if (varied && flowers)
                {
                    // Vary dominant species across broad patches with scattered companion plants.
                    float group = Mathf.PerlinNoise(p.x * .13f + 83, p.z * .13f + 7);
                    float species = kind < .24f ? kind / .24f : Mathf.Clamp01((group - .22f) * 1.81f);
                    int index = Mathf.Min(Flowers.Length - 1, (int)(species * Flowers.Length));
                    add(Flowers[index], p, .72f + .54f * size, yaw, .88f + .22f * tone, normal);
                }
                else if (varied)
                {
                    float edge = Edge(p, cell * (.66f + .72f * tone));
                    if (priority * 3 >= rule.density * (1 - edge * .32f))
                    {
                        continue;
                    }
                    float growth = Mathf.PerlinNoise(p.x * .31f + 13, p.z * .31f + 73);
                    float tall = Mathf.Clamp01((growth - .28f) * 2.4f) * (1 - .65f * edge);
                    float mix = .65f * kind + .35f * tall;
                    int index = mix < .28f ? 0 : mix < .4f ? 1 : mix < .54f ? 2 : mix < .68f ? 3 :
                        mix < .78f ? 4 : mix < .89f ? 5 : 6;
                    if (kind < .06f)
                    {
                        index = 7;
                    }
                    float scale = (.71f + .35f * size + .22f * tall) * (1 - edge * .29f);
                    add(Grasses[index], p, scale, yaw, .78f + .21f * tone + .065f * tall - .06f * edge, normal);
                }
                else if (flowers)
                {
                    // Nearby plants tend to share a species, with occasional contrasting blooms.
                    float mix = .82f * Mathf.PerlinNoise(p.x * .19f + 73, p.z * .19f + 9) + .18f * kind;
                    string name = mix < .44f ? "Buttercup" : mix < .56f ? "Aster" : "Peach";
                    add(name, p, .76f + .48f * size, yaw, .85f + .25f * tone, Vector3.up);
                }
                else
                {
                    string name = kind < .08f ? "Herb" : kind < .52f ? "Grass" : "Meadow";
                    add(name, p, .56f + .5f * size, yaw, .76f + .35f * tone, Vector3.up);
                }
            }
        }
    }
}
