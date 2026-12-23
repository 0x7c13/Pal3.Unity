// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Editor
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using Pal3.Core.Contract.Constants;
    using Pal3.Core.DataReader;
    using Pal3.Core.DataReader.Cpk;
    using Pal3.Core.DataReader.Nav;
    using Pal3.Core.DataReader.Pol;
    using Pal3.Core.FileSystem;
    using Pal3.Core.Primitives;
    using Pal3.Game.Constants;
    using Pal3.Game.Scene.Details;
    using UnityEditor;
    using UnityEngine;

    public static partial class SnowBaker
    {
        [MenuItem(GameConstants.AppName + "/Bake Snow")]
        public static void Bake()
        {
            const string game = GameConstants.AppName;
            string root = Environment.GetEnvironmentVariable(game + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + game);
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            var archives = SnowCatalog.Scenes.Select(key => key.Split('/')[0]).ToHashSet(StringComparer.OrdinalIgnoreCase);
#if PAL3A
            archives.Add("scn");
#endif
            foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "scene")))
            {
                // Large cities can be split across q02_01.cpk, q02_02.cpk, etc.
                if (path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase) &&
                    archives.Contains(Path.GetFileNameWithoutExtension(path).Split('_')[0]))
                {
                    files.Mount(Path.GetRelativePath(root, path), 936);
                }
            }

            var maps = new JObject();
            var pages = new Dictionary<string, byte[]>();
            foreach (string key in SnowCatalog.Scenes)
            {
                string[] parts = key.Split('/');
                string city = parts[0];
                string room = parts[1];
                using var nav = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetNavFileVirtualPath(city, room)));
                // Only the static scene model is in world space. Prop meshes
                // use object-local coordinates and would mask unrelated tiles.
                using var pol = new SafeBinaryReader(files.ReadAllBytes($"{city}.cpk\\{room}\\{room}.pol"));
                var layers = new NavFileReader().Read(nav, 936).Layers.Where((_, i) =>
                    !(key == "m08/1a" && i == 0 || city == "m22" && i == 1)).ToArray();
                if (layers.Length is < 1 or > 2 || layers.Length == 2 && key != "m08/1b")
                {
                    throw new InvalidDataException("Unsupported snow layers " + key);
                }
                var model = new PolFileReader().Read(pol, 936);
                var materials = new SortedSet<string>(StringComparer.Ordinal);
                var origins = new JArray();
                int width = layers.Max(layer => layer.Width);
                int height = layers.Sum(layer => layer.Height);
                var page = new byte[width * height * 2];
                int row = 0;
                foreach (var layer in layers)
                {
                    var min = layer.GameBoxMinWorldPosition;
                    origins.Add(new JArray(-min.X / 20d, min.Z / 20d - row * .6));
                    Rasterize(city, model, layer, materials, page, width, row);
                    row += layer.Height;
                }
                if (materials.Count == 0 || !SnowCatalog.HasFootprintCoverage(page))
                {
                    throw new InvalidDataException("Empty snow surface " + key);
                }
                maps[key] = new JArray(width, height, origins, new JArray(materials));
                pages.Add(key.Replace('/', '_'), page);
            }

            var contacts = MeasureClips(files);
            string folder = ScenePackEdition.SnowSource;
            Directory.CreateDirectory(folder);
            foreach (var (name, bytes) in pages)
            {
                File.WriteAllBytes($"{folder}/{name}.bytes", bytes);
            }
            File.WriteAllText(folder + "/Maps.json", maps.ToString(Formatting.None));
            File.WriteAllText(folder + "/Contacts.json", contacts.ToString(Formatting.None));
            ScenePackEdition.RefreshSnow();
            Debug.Log($"Baked {game} snow for {maps.Count} scenes and {contacts.Count} clips");
        }

        private static float Coverage(string city, string texture, int floor)
        {
            string name = Path.GetFileNameWithoutExtension(texture);
            return city switch
            {
                "m22" when name is "03" or "di-2" or "16" or "18" or "19" or "20" or "21" or "22" or "23"
                    => floor == 5 ? .96f : floor == 2 ? .43f : 0,
                "m08" when floor == 5 => .92f,
                "q15" when name.StartsWith("di-") || name.StartsWith("lu-")
                    => floor == 5 ? name.StartsWith("lu-") ? .76f : .98f : .33f,
                "q02" when name.StartsWith("dimian-") => .81f,
                "q02" when name.StartsWith("lu") || name is "m02_1_19" or "q02h_11" or "q02h_17" or "q02h_5" or "houshanjitan-b" => .60f,
                "m06" when name.EndsWith("_02") && floor == 2 => .47f,
                _ => 0
            };
        }

        private static void Rasterize(string city, PolFile model, NavLayer layer, SortedSet<string> materials,
            byte[] page, int stride, int row)
        {
            int w = layer.Width;
            int h = layer.Height;
            var min = layer.GameBoxMinWorldPosition;
            var gap = Enumerable.Repeat(.2d, w * h).ToArray();
            var roof = new bool[w * h];
            var hits = new string[w * h];
            bool town = city[0] == 'q';

            // Project opaque triangles onto tile centres. Choose the nearest floor
            // before filtering by texture, so bridges and roofs stay clear.
            foreach (var mesh in model.Meshes)
            {
                foreach (var part in mesh.Textures)
                {
                    if (part.BlendFlag != GameBoxBlendFlag.Opaque)
                    {
                        continue;
                    }
                    string texture = part.Material.TextureFileNames.LastOrDefault()?.ToLowerInvariant();
                    var indices = part.GameBoxTriangles;
                    var vertices = mesh.VertexInfo.GameBoxPositions;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        Visit(vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]], texture);
                    }
                }
            }

            void Visit(GameBoxVector3 a, GameBoxVector3 b, GameBoxVector3 c, string texture)
            {
                var u = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
                var v = new Vector3(c.X - a.X, c.Y - a.Y, c.Z - a.Z);
                float slope = Mathf.Abs(Vector3.Cross(u, v).normalized.y);
                if (slope <= .35f)
                {
                    return;
                }
                int left = Math.Max(0, (int)Math.Ceiling((Math.Min(a.X, Math.Min(b.X, c.X)) - min.X) / 12d - .500001));
                int top = Math.Max(0, (int)Math.Ceiling((Math.Min(a.Z, Math.Min(b.Z, c.Z)) - min.Z) / 12d - .500001));
                int right = Math.Min(w - 1, (int)Math.Floor((Math.Max(a.X, Math.Max(b.X, c.X)) - min.X) / 12d - .499999));
                int bottom = Math.Min(h - 1, (int)Math.Floor((Math.Max(a.Z, Math.Max(b.Z, c.Z)) - min.Z) / 12d - .499999));
                double den = (double)u.x * v.z - (double)v.x * u.z;
                for (int z = top; z <= bottom; z++)
                {
                    for (int x = left; x <= right; x++)
                    {
                        double dx = min.X + (x + .5) * 12 - a.X;
                        double dz = min.Z + (z + .5) * 12 - a.Z;
                        double s = (dx * v.z - dz * v.x) / den;
                        double t = (dz * u.x - dx * u.z) / den;
                        if (s < -1e-6 || t < -1e-6 || s + t > 1.000001)
                        {
                            continue;
                        }
                        int k = z * w + x;
                        double delta = (a.Y + s * u.y + t * v.y - layer.Tiles[k].GameBoxYPosition) / 20;
                        roof[k] |= town && delta is > 1.5 and < 16;
                        if (slope > .72f && Math.Abs(delta) < gap[k])
                        {
                            gap[k] = Math.Abs(delta);
                            hits[k] = texture;
                        }
                    }
                }
            }

            var strength = new double[w * h];
            for (int k = 0; k < hits.Length; k++)
            {
                var tile = layer.Tiles[k];
                if (hits[k] == null || roof[k] || !tile.HasGround())
                {
                    continue;
                }
                float value = Coverage(city, hits[k], (int)tile.FloorType);
                if (value > 0)
                {
                    materials.Add(hits[k]);
                    strength[k] = Math.Min(1, value + .27 * Math.Max(0, 6 - tile.DistanceToNearestObstacle) / 5);
                }
            }

            // Extend heights into the unpainted border for bilinear sampling.
            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    int k = z * w + x;
                    double sum = 0, weights = 0, height = 0;
                    for (int j = Math.Max(0, z - 1); j <= Math.Min(h - 1, z + 1); j++)
                    {
                        for (int i = Math.Max(0, x - 1); i <= Math.Min(w - 1, x + 1); i++)
                        {
                            int neighbour = j * w + i;
                            if (strength[neighbour] == 0)
                            {
                                continue;
                            }
                            int weight = (i == x ? 2 : 1) * (j == z ? 2 : 1);
                            sum += weight * strength[neighbour];
                            height += weight * layer.Tiles[neighbour].GameBoxYPosition / 20d;
                            weights += weight;
                        }
                    }
                    int offset = ((row + z) * stride + x) * 2;
                    if (strength[k] > 0 && x > 0 && z > 0 && x < w - 1 && z < h - 1)
                    {
                        page[offset] = checked((byte)Math.Round((.6 * strength[k] + .4 * sum / 16) * 255));
                    }
                    double y = strength[k] > 0 ? layer.Tiles[k].GameBoxYPosition / 20d : height / Math.Max(1, weights);
                    page[offset + 1] = checked((byte)Math.Round((y + 8) * 5));
                }
            }
        }
    }
}
