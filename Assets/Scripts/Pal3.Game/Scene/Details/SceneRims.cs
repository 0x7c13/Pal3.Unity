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
        // A bank requires a shared topological seam. Path margins, holes and
        // water boundaries are never inferred from a drop in NAV height.
        private void PopulateRims(PolFile file, Dictionary<string, string> table, int layer, ScenePlacements.Emit emit)
        {
            var edges = new HashSet<(Vector3Int, Vector3Int)>();
            static Vector3Int Key(Vector3 v) => Vector3Int.RoundToInt(v * 100);
            var random = new System.Random(4301);
            float Next() => (float)random.NextDouble();
            int remaining = 2350;
            void Edge(Vector3 a, Vector3 b, Vector3 c, bool top)
            {
                Vector3 dir = b - a;
                float length = dir.magnitude;
                if (length < .53f || Mathf.Abs(dir.y) > .26f * length)
                    return;
                var va = Key(a);
                var vb = Key(b);
                if (!top)
                {
                    if (Mathf.Min(a.y, b.y) - c.y > 1.2f)
                    {
                        edges.Add((va, vb));
                        edges.Add((vb, va));
                    }
                    return;
                }
                if (!edges.Contains((va, vb)))
                    return;
                var outward = Vector3.Cross(dir, Vector3.up).normalized;
                if (Vector3.Dot(outward, c - a) > 0)
                    outward = -outward;
                float yaw = Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg;
                for (float u = .18f + Next() * .38f; u < length && remaining > 3; u += .44f + Next() * .32f)
                {
                    var p = Vector3.Lerp(a, b, u / length);
                    float patch = Mathf.PerlinNoise(42 + p.x * .29f, 31 + p.z * .29f);
                    if (patch < .29f)
                        continue;
                    int owner = 0;
                    float height = 1;
                    for (int l = 0; l < _map.GetLayerCount(); l++)
                    {
                        if (!_map.TryGetTile(p - outward * .32f, l, out var tile) || !tile.HasGround())
                            continue;
                        float delta = Mathf.Abs(tile.GameBoxYPosition.ToUnityYPosition() - p.y);
                        if (delta < height)
                        {
                            height = delta;
                            owner = l;
                        }
                    }
                    if (owner != layer)
                        continue;
                    float scale = .67f + .53f * Next() + .31f * (patch - .5f);
                    float tone = .71f + Next() * .26f;
                    void Add(string model, Vector3 point, float size)
                    {
                        emit(model + random.Next(3), point, size, yaw, tone, Vector3.up);
                        remaining--;
                    }
                    if (Next() < .82f)
                        Add("Lip", p - outward * .12f, scale);
                    if (patch > .42f && Next() < .7f)
                    {
                        var inward = Vector3.Lerp(p, c, Mathf.Min(.6f, (.28f + Next() * .58f) / Mathf.Max(.1f, Vector3.Distance(p, c))));
                        Add("Fringe", inward, scale * 1.6f);
                    }
                    if (patch > .51f && Next() < .28f)
                        Add("Ledge", p - outward * .12f, scale);
                    if (patch > .44f && Next() < .68f)
                        Add("Fall", p + outward * .07f, scale * (.79f + Next() * .91f));
                }
            }
            for (int pass = 0; pass < 2; pass++)
                foreach (var node in file.Meshes)
                    foreach (var part in node.Textures)
                    {
                        var files = part.Material.TextureFileNames;
                        bool top = pass == 1;
                        if (files.Length == 0 || !table.TryGetValue(files[^1] ?? "", out var type) || type != (top ? "grass" : "rim"))
                            continue;
                        var indices = part.GameBoxTriangles;
                        var pos = node.VertexInfo.GameBoxPositions;
                        for (int i = 0; i < indices.Length; i += 3)
                        {
                            var a = pos[indices[i]].ToUnityPosition();
                            var b = pos[indices[i + 1]].ToUnityPosition();
                            var c = pos[indices[i + 2]].ToUnityPosition();
                            var n = Vector3.Cross(c - a, b - a).normalized;
                            if (top ? n.y < .93f : Mathf.Abs(n.y) > .48f)
                                continue;
                            Edge(a, b, c, top);
                            Edge(b, c, a, top);
                            Edge(c, a, b, top);
                        }
                    }
        }
    }
}
