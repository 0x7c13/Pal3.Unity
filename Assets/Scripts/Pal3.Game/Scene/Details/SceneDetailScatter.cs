// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using UnityEngine;
    using Random = System.Random;

    internal sealed class SceneDetailScatter
    {
        private readonly SceneDetailProfile _profile;
        private readonly PolFile _geometry;
        private readonly Tilemap _map;
        private readonly Vector3[] _objects;
        private readonly Random _random;
        private Action<string, Vector3, float, float, float> _add;

        public SceneDetailScatter(SceneDetailProfile profile, PolFile geometry, Tilemap map, ScnObjectInfo[] objects)
        {
            _profile = profile;
            _geometry = geometry;
            _map = map;
            _objects = Array.ConvertAll(objects, item => item.GameBoxPosition.ToUnityPosition());
            _random = new Random(profile.seed);
        }

        private float Next() => (float)_random.NextDouble();

        private bool Path(Vector3 p)
        {
            for (int layer = 0; layer < _map.GetLayerCount(); layer++)
            {
                if (_map.TryGetTile(p, layer, out var tile) && tile.IsWalkable() &&
                    Mathf.Abs(tile.GameBoxYPosition.ToUnityYPosition() - p.y) < 2)
                {
                    return true;
                }
            }
            return false;
        }

        private bool NearObject(Vector3 p)
        {
            foreach (var position in _objects)
            {
                if ((position - p).sqrMagnitude < 5)
                {
                    return true;
                }
            }
            return false;
        }

        internal void Populate(Action<string, Vector3, float, float, float> add, Action<string, Vector3, float, float, float> ground)
        {
            _add = add;
            _ground = ground;
            var rocks = new Random(_profile.seed ^ 1357);
            foreach (var prop in _profile.props)
            {
                if (_profile.DensityAt(prop.point) > 0)
                {
                    add(prop.kind, prop.point, prop.scale, prop.yaw, 1);
                }
            }
            foreach (var mesh in _geometry.Meshes)
            {
                foreach (var part in mesh.Textures)
                {
                    var names = part.Material.TextureFileNames;
                    if (names.Length == 0)
                    {
                        continue;
                    }
                    string surface = names[^1]?.ToLowerInvariant();
                    float rate = surface switch
                    {
                        "m02_1_17.tga" or "m02_1_22.tga" => 1.5f,
                        "m02_1_19.tga" => .66f,
                        "m02_1_21.tga" => 1.65f,
                        "m02_1_03.tga" or "m02_1_03_2.tga" => .094f,
                        "q03_d1.tga" => 2.55f,
                        "q03_d4.tga" or "q03_d6.tga" or "q03_d10.tga" => .95f,
                        "di-1.tga" => .14f,
                        "shu-1.tga" => .4f,
                        _ => 0
                    };
                    bool bank = surface is "m02_1_13.tga" or "m02_1_14.tga" or "m02_1_23.tga" or "po-4.tga" or "po-1.tga";
                    if (rate <= 0 && !bank)
                    {
                        continue;
                    }
                    bool crown = surface is "m02_1_03.tga" or "m02_1_03_2.tga" or "shu-1.tga";
                    var indices = part.GameBoxTriangles;
                    var vertices = mesh.VertexInfo.GameBoxPositions;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        Vector3 a = vertices[indices[i]].ToUnityPosition();
                        Vector3 u = vertices[indices[i + 2]].ToUnityPosition() - a;
                        Vector3 v = vertices[indices[i + 1]].ToUnityPosition() - a;
                        if (bank)
                        {
                            DressBank(a, u, v, rocks);
                            continue;
                        }
                        Vector3 normal = Vector3.Cross(u, v);
                        if (normal.y < (crown ? .42f : .74f) * normal.magnitude)
                        {
                            continue;
                        }
                        // Sample the actual upper face, never a vertical projection onto another floor.
                        int candidates = Mathf.FloorToInt(normal.y * rate + Next());
                        for (int j = 0; j < candidates; j++)
                        {
                            float s = Mathf.Sqrt(Next());
                            Vector3 p = a + Vector3.Lerp(u, v, Next()) * s;
                            float threshold = Next() * 2;
                            float choice = Next();
                            float size = .67f + Next() * .72f;
                            float yaw = Next() * 360;
                            float tint = .76f + Next() * .36f;
                            if (threshold >= _profile.DensityAt(p))
                            {
                                continue;
                            }
                            if (crown)
                            {
                                // Preserve the ground scatter sequence when replacing whole trees.
                                continue;
                            }
                            if (p.y < -2 && surface.StartsWith("q03_", StringComparison.Ordinal))
                            {
                                continue;
                            }
                            if (NearObject(p))
                            {
                                continue;
                            }
                            Ground(p, surface, choice, size, yaw, tint);
                        }
                    }
                }
            }
        }

        private void DressBank(Vector3 a, Vector3 u, Vector3 v, Random random)
        {
            Vector3 b = a + u;
            Vector3 c = a + v;
            var normal = Vector3.Cross(u, v).normalized;
            // Use the lower contour only. The two triangles of a wall share one bottom edge.
            if (a.y > b.y)
            {
                (a, b) = (b, a);
            }
            if (b.y > c.y)
            {
                (b, c) = (c, b);
            }
            if (a.y > b.y)
            {
                (a, b) = (b, a);
            }
            if (b.y - a.y > .48f || c.y - b.y < 1.8f || normal.y is < -.14f or > .82f)
            {
                return;
            }
            float Sample() => (float)random.NextDouble();
            int count = Mathf.FloorToInt(Vector3.Distance(a, b) * .32f + Sample());
            for (int j = 0; j < count; j++)
            {
                var point = Vector3.Lerp(a, b, (j + .16f + Sample() * .68f) / count);
                float size = .52f + Sample() * 1.19f;
                if (NearObject(point) || Path(point) || _profile.DensityAt(point) <= Sample() * 1.32f)
                {
                    continue;
                }
                var offset = Vector3.Cross(Vector3.up, normal).normalized * size;
                float yaw = Mathf.Atan2(normal.x, normal.z) * Mathf.Rad2Deg;
                float tone = .89f + Sample() * .24f;
                _add("Outcrop" + random.Next(3), point, size, yaw + Sample() * 40 - 20, tone);
                _add("Outcrop" + random.Next(3), point + offset * .92f, size * .54f, yaw - 23, tone * .92f);
                _add("Fern", point + offset * .82f + Vector3.up * size * .27f, size * 1.15f, yaw, tone);
            }
        }

        private Action<string, Vector3, float, float, float> _ground;

        private void Ground(Vector3 p, string surface, float choice, float size, float yaw, float tone)
        {
            float band = Mathf.PerlinNoise(p.x * .31f + 37, p.z * .31f + 12);
            bool walk = Path(p);
            bool dirt = surface is "di-1.tga" or "m02_1_19.tga";
            if (dirt && (band < .52f || (walk && band < .63f)))
            {
                return;
            }
            if (surface == "di-1.tga" && (p.y < -.2f || !walk && band < .61f))
            {
                return;
            }
            if (band < .32f)
            {
                return;
            }
            string kind = choice switch
            {
                < .008f => "Gravel",
                < .054f => "Aster",
                < .085f => "Buttercup",
                < .12f => "Peach",
                < .15f => "Fern",
                < .25f => "Herb",
                < .42f => "Grass",
                _ => "Meadow"
            };
            if (surface == "m02_1_21.tga")
            {
                kind = choice < .23f ? "Fern" : "Herb";
                size *= 1.45f;
            }
            if (walk)
            {
                size = Mathf.Min(.98f, size * .96f);
                if (dirt)
                {
                    kind = "Meadow";
                    size *= .55f;
                }
            }
            else
            {
                size *= 1.27f;
            }
            _ground(kind, p, size * (.65f + band), yaw, tone);
        }
    }
}
