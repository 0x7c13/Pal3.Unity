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
        // Root fans follow the visible turf mesh. A tall trunk blocks NAV at
        // its own foot, so a walkable-tile test alone would leave a bare halo.
        private void PopulateRoots(PolFile file, Dictionary<string, string> table, int layer, ScenePlacements.Emit emit)
        {
            var bases = new List<Vector3>();
            var turf = new Dictionary<Vector2Int, List<(Vector3 a, Vector3 u, Vector3 v)>>();
            Vector2Int Cell(Vector3 p) => new(Mathf.FloorToInt(p.x / 6), Mathf.FloorToInt(p.z / 6));
            foreach (var node in file.Meshes)
                foreach (var part in node.Textures)
                {
                    var files = part.Material.TextureFileNames;
                    var ids = part.GameBoxTriangles;
                    if (ids.Length == 0 || files.Length == 0 || !table.TryGetValue(files[^1] ?? "", out var type))
                        continue;
                    var pos = node.VertexInfo.GameBoxPositions;
                    if (type == "tree" && ids.Length >= 24)
                    {
                        var bounds = new Bounds(pos[ids[0]].ToUnityPosition(), Vector3.zero);
                        foreach (int id in ids)
                            bounds.Encapsulate(pos[id].ToUnityPosition());
                        if (bounds.size.y < 2.4f || bounds.size.x > 18 || bounds.size.z > 18)
                            continue;
                        var center = Vector3.zero;
                        int n = 0;
                        foreach (int id in ids)
                        {
                            var w = pos[id].ToUnityPosition();
                            if (w.y <= bounds.min.y + .23f)
                            {
                                center += w;
                                n++;
                            }
                        }
                        if (n >= 3)
                            bases.Add(center / n);
                    }
                    if (type != "grass")
                        continue;
                    for (int i = 0; i < ids.Length; i += 3)
                    {
                        var a = pos[ids[i]].ToUnityPosition();
                        var b = pos[ids[i + 1]].ToUnityPosition();
                        var c = pos[ids[i + 2]].ToUnityPosition();
                        if (Vector3.Cross(c - a, b - a).normalized.y < .93f)
                            continue;
                        var min = Cell(Vector3.Min(a, Vector3.Min(b, c)));
                        var max = Cell(Vector3.Max(a, Vector3.Max(b, c)));
                        if (max.x - min.x > 30 || max.y - min.y > 30)
                            continue;
                        for (int x = min.x; x <= max.x; x++)
                            for (int y = min.y; y <= max.y; y++)
                            {
                                var key = new Vector2Int(x, y);
                                if (!turf.TryGetValue(key, out var list))
                                    turf.Add(key, list = new());
                                list.Add((a, c - a, b - a));
                            }
                    }
                }
            var random = new System.Random(8277);
            float Next() => (float)random.NextDouble();
            int count = 0;
            foreach (var root in bases)
                for (int j = 0; j < 14; j++)
                {
                    var angle = j * 2.4f + Next() * .31f;
                    var q = root + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (.76f + Next() * 1.35f);
                    if (!turf.TryGetValue(Cell(q), out var list))
                        continue;
                    foreach (var (a, u, v) in list)
                    {
                        var up = Vector3.Cross(u, v);
                        float x = Vector3.Cross(q - a, v).y / up.y;
                        float z = Vector3.Cross(u, q - a).y / up.y;
                        if (x < 0 || z < 0 || x + z > 1)
                            continue;
                        var p = a + x * u + z * v;
                        if (Mathf.Abs(root.y - p.y) > 1.3f)
                            continue;
                        int owner = 0;
                        float best = 1.2f;
                        for (int l = 0; l < _map.GetLayerCount(); l++)
                        {
                            if (!_map.TryGetTile(p, l, out var tile) || !tile.HasGround())
                                continue;
                            float delta = Mathf.Abs(tile.GameBoxYPosition.ToUnityYPosition() - p.y);
                            if (delta < best)
                            {
                                best = delta;
                                owner = l;
                            }
                        }
                        if (layer != owner)
                            break;
                        bool blocked = false;
                        foreach (var obj in _objects)
                        {
                            if ((obj - p).sqrMagnitude < 1.96f)
                            {
                                blocked = true;
                                break;
                            }
                        }
                        if (blocked)
                            break;
                        string name = j % 6 == 2 ? "Cap" : j % 3 == 0 ? "Fern" : "Shrub";
                        emit(name + random.Next(3), p - Vector3.up * .019f, .72f + Next() * .82f, Next() * 360, .71f + Next() * .29f, up.normalized);
                        if (++count >= 840)
                            return;
                        break;
                    }
                }
        }
    }
}
