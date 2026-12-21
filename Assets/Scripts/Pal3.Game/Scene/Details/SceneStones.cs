// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using UnityEngine;
    using Random = System.Random;

    internal sealed partial class SceneScatter
    {
        private readonly ScnFile _scene;

        internal static void ValidateStones(string[] rows, ScenePackModels models)
        {
            if (rows is not { Length: > 0 and <= 4096 })
            {
                throw new InvalidDataException("需要山石地表清单");
            }
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var palettes = new HashSet<string>();
            foreach (string row in rows)
            {
                int end = row.LastIndexOf('/');
                if (end <= 0 || row[(end + 1)..] is not ("Earth" or "Moss" or "Shore" or "Slate") || !paths.Add(row[..end]))
                {
                    throw new InvalidDataException("山石地表重复或类型无效 " + row);
                }
                palettes.Add(row[(end + 1)..]);
            }
            var surfaces = new string[paths.Count];
            paths.CopyTo(surfaces);
            ScenePackRules.ValidateSurfaces(surfaces);
            foreach (string palette in palettes)
            {
                for (int i = 0; i < 6; i++)
                {
                    models.Require(palette + i);
                }
            }
        }

        private bool SupportsStone(Vector3 point, float radius, int layer, bool large)
        {
            if (_map.IsPositionInsidePortalArea(point, layer))
            {
                return false;
            }
            foreach (var other in _objects)
            {
                if ((point - other).sqrMagnitude < 6.25f)
                {
                    return false;
                }
            }
            foreach (var npc in _scene.NpcInfos)
            {
                var delta = new Vector2(point.x - npc.GameBoxXPosition.ToUnityXPosition(), point.z - npc.GameBoxZPosition.ToUnityZPosition());
                if (delta.sqrMagnitude < 4)
                {
                    return false;
                }
            }
            for (int other = 0; other < _map.GetLayerCount(); other++)
            {
                if (other != layer && _map.TryGetTile(point, other, out var floor) && floor.HasGround() &&
                    Mathf.Abs(floor.GameBoxYPosition.ToUnityYPosition() - point.y) < 1.8f)
                {
                    return false;
                }
            }

            // Check the footprint, not just the centre. Keep the full boulder off walkable cells.
            var extent = new Vector3(radius, 0, radius);
            var a = _map.GetTilePosition(point - extent, layer);
            var b = _map.GetTilePosition(point + extent, layer);
            for (int x = Math.Min(a.x, b.x); x <= Math.Max(a.x, b.x); x++)
            {
                for (int z = Math.Min(a.y, b.y); z <= Math.Max(a.y, b.y); z++)
                {
                    if (!_map.TryGetTile(new Vector2Int(x, z), layer, out var tile) ||
                        tile.FloorType is not (FloorType.Soil or FloorType.Sand or FloorType.Rock2 or FloorType.Mud or
                            FloorType.Grass or FloorType.Plant or FloorType.Default) ||
                        large && tile.IsWalkable() || !large && !tile.HasGround() ||
                        tile.HasGround() && Mathf.Abs(point.y - tile.GameBoxYPosition.ToUnityYPosition()) > .23f + radius * .32f)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private void PopulateStones(PolFile file, ScenePackRule rule, int layer, ScenePlacements.Emit emit)
        {
            var materials = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string prefix = $"{GameConstants.AppName}/{_info.CityName}/{_info.Model}/";
            foreach (string row in rule.surfaces)
            {
                if (row.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    int end = row.LastIndexOf('/');
                    materials.Add(row[prefix.Length..end], row[(end + 1)..]);
                }
            }
            if (materials.Count == 0)
            {
                return;
            }
            int seed = rule.seed ^ layer;
            foreach (char value in prefix.ToLowerInvariant())
            {
                seed = unchecked(seed * 31 + value);
            }
            var sample = new Random(seed);
            var occupied = new Dictionary<Vector2Int, List<(Vector3 Point, float Radius)>>();
            int limit = 9500 / _map.GetLayerCount();
            var candidates = new List<(float Rank, string Name, Vector3 Point, float Radius, float Yaw, float Tone, Vector3 Normal)>();
            float Next() => (float)sample.NextDouble();
            float offset = Next() * 71;
            bool Reserve(Vector3 p, float radius)
            {
                var key = new Vector2Int(Mathf.FloorToInt(p.x / 2), Mathf.FloorToInt(p.z / 2));
                for (int x = -1; x <= 1; x++)
                {
                    for (int z = -1; z <= 1; z++)
                    {
                        if (!occupied.TryGetValue(key + new Vector2Int(x, z), out var nearby))
                        {
                            continue;
                        }
                        foreach (var item in nearby)
                        {
                            float space = (item.Radius + radius) * .93f;
                            if ((item.Point - p).sqrMagnitude < space * space)
                            {
                                return false;
                            }
                        }
                    }
                }
                if (!occupied.TryGetValue(key, out var bucket))
                {
                    occupied.Add(key, bucket = new());
                }
                bucket.Add((p, radius));
                return true;
            }

            foreach (var mesh in file.Meshes)
            {
                var vertices = mesh.VertexInfo.GameBoxPositions;
                foreach (var part in mesh.Textures)
                {
                    var names = part.Material.TextureFileNames;
                    if (names.Length == 0 || !materials.TryGetValue(names[^1], out string palette))
                    {
                        continue;
                    }
                    float abundance = palette switch
                    {
                        "Moss" => .48f,
                        "Earth" => .76f,
                        "Shore" => 1f,
                        _ => 1.23f
                    };
                    var indices = part.GameBoxTriangles;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        var origin = vertices[indices[i]].ToUnityPosition();
                        var u = vertices[indices[i + 2]].ToUnityPosition() - origin;
                        var v = vertices[indices[i + 1]].ToUnityPosition() - origin;
                        var cross = Vector3.Cross(u, v);
                        if (cross.y < .001f || cross.y < .90f * cross.magnitude)
                        {
                            continue;
                        }
                        var normal = cross.normalized;
                        int count = Math.Min(8192, Mathf.FloorToInt(cross.y * .44f + Next()));
                        for (int j = 0; j < count; j++)
                        {
                            var p = origin + Vector3.Lerp(u, v, Next()) * Mathf.Sqrt(Next());
                            if (!_map.TryGetTile(p, layer, out var tile))
                            {
                                continue;
                            }
                            bool large = !tile.IsWalkable();
                            // Broad gaps break up long verges. Shorter streaks collect debris down
                            // a slope or along a weathered seam on level terrain.
                            float bank = Mathf.PerlinNoise(offset + p.x * .082f, p.z * .082f - offset);
                            float trace = Mathf.PerlinNoise(p.x * .39f - offset, p.z * .31f + offset);
                            float cover = Mathf.SmoothStep(0, 1, (bank * .48f + trace * .52f - .355f) * 3.24f);
                            float edge = large ? 1.35f : tile.DistanceToNearestObstacle <= 3 ? .90f : .33f;
                            float probability = (.018f + .71f * cover * cover) * edge * abundance;
                            float rank = Next();
                            int familySeed = sample.Next();
                            if (rank > probability * 3 || large && !NearGround(p, layer))
                            {
                                continue;
                            }

                            var family = new Random(familySeed);
                            float Pick() => (float)family.NextDouble();
                            float roll = Pick();
                            float size = large ? .20f + .68f * roll * roll : .047f + .13f * roll * roll;
                            float load = Pick();
                            int companions = Mathf.FloorToInt(load * load * (large ? 10 : 7) * (.56f + cover * .65f));
                            float direction = normal.y < .993f ? Mathf.Atan2(normal.z, normal.x) : bank * 10;
                            direction += (Pick() - .5f) * 1.8f;
                            float familyTone = .83f + Pick() * .27f;
                            for (int k = 0; k <= companions; k++)
                            {
                                // A few large fragments sit close to the parent. Small chips travel farther.
                                float travel = Pick();
                                float radius = k == 0 ? size : Mathf.Max(.026f, size * (.14f + .55f * Pick()) * (1 - travel * .49f));
                                bool block = large && radius > .18f;
                                int form = block ? family.Next(3, 6) : family.Next(0, 3);
                                float yaw = Pick() < .43f ? Pick() * 360 : Mathf.Repeat(-direction * Mathf.Rad2Deg + 64 * (Pick() - .5f), 360);
                                float tone = familyTone + (Pick() - .5f) * .24f;
                                var point = p;
                                if (k > 0)
                                {
                                    float angle = direction + (Pick() - .5f) * (Pick() < .72f ? 1.8f : 6.28f);
                                    float distance = (size + radius) * (1.04f + travel * travel * 1.75f) + .21f * travel;
                                    var delta = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * distance;
                                    delta.y = -Vector3.Dot(normal, delta) / normal.y;
                                    point += delta;
                                }
                                // Require support on this exact POL triangle, including each satellite's footprint.
                                var local = point - origin;
                                float inset = radius * (block ? .84f : .46f);
                                if (Vector3.Dot(Vector3.Cross(u, local), normal) < inset * u.magnitude ||
                                    Vector3.Dot(Vector3.Cross(local, v), normal) < inset * v.magnitude ||
                                    Vector3.Dot(Vector3.Cross(v - u, local - u), normal) < inset * (v - u).magnitude ||
                                    !SupportsStone(point, radius * 1.2f, layer, block) || !Reserve(point, radius))
                                {
                                    continue;
                                }
                                if (rank <= probability * rule.density)
                                {
                                    candidates.Add((rank / probability, palette + form, point - Vector3.up * (radius * .055f), radius, yaw, tone, normal));
                                }
                            }
                        }
                    }
                }
            }
            // Apply the budget over the whole layer. Families share a rank and stay together.
            if (candidates.Count > limit)
            {
                candidates.Sort((a, b) => a.Rank.CompareTo(b.Rank));
            }
            for (int i = 0; i < Math.Min(limit, candidates.Count); i++)
            {
                var item = candidates[i];
                emit(item.Name, item.Point, item.Radius, item.Yaw, item.Tone, item.Normal);
            }
        }

        private bool NearGround(Vector3 point, int layer)
        {
            // Obstacle cells may have no authored elevation. Match a nearby floor on the same layer.
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * .25f;
                var probe = point + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * 1.43f;
                if (_map.TryGetTile(probe, layer, out var tile) && tile.IsWalkable() &&
                    Mathf.Abs(point.y - tile.GameBoxYPosition.ToUnityYPosition()) < .46f)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
