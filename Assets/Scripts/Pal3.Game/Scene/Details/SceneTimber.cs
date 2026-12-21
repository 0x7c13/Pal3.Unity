// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Pol;
    using Engine.Extensions;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal sealed partial class SceneDetailForest
    {
        private sealed class Timber
        {
            internal readonly List<Vector3> Points = new();
            internal readonly List<Vector2> UV = new();
            internal readonly List<Color32> Tones = new();
            internal readonly List<int> Faces = new();

            private void Add(Vector3 p, Vector2 uv, float tone)
            {
                Points.Add(p);
                UV.Add(uv);
                byte v = (byte)Mathf.Clamp(tone, 0, 255);
                Tones.Add(new Color32(v, v, v, 0));
            }

            private void Tri(int a, int b, int c)
            {
                Faces.Add(a);
                Faces.Add(b);
                Faces.Add(c);
            }

            // Fluted foot, tapered barrel, raised cambium, recessed cut face.
            internal void Stump(Bounds bounds)
            {
                const int n = 20;
                float angle = bounds.center.x * 2.29f + bounds.center.z;
                var center = bounds.center;
                center.y = bounds.min.y;
                float h = bounds.size.y;
                float r = Mathf.Min(bounds.extents.x, bounds.extents.z);
                int start = Points.Count;
                for (int i = 0; i <= n; i++)
                {
                    float theta = angle + 2 * Mathf.PI * (i % n) / n;
                    var ray = new Vector3(Mathf.Cos(theta), 0, Mathf.Sin(theta));
                    float flare = Mathf.Pow(.5f + .5f * Mathf.Sin(5 * theta + angle), 3);
                    float rim = .62f + .035f * Mathf.Sin(3 * theta) + .025f * Mathf.Sin(7 * theta);
                    float top = .969f + .021f * Mathf.Sin(3 * theta - angle);
                    float u = (float)i / n;
                    void Ring(float radius, float y, float t, float tone) =>
                        Add(center + ray * (r * radius) + Vector3.up * (h * y), new Vector2(u, t), tone);
                    Ring(.76f + .24f * flare, 0, .02f, 122 + flare * 44);
                    Ring(rim + .15f * flare, .32f, .18f, 165 + flare * 30);
                    Ring(rim + .035f, top - .08f, .42f, 190);
                    Ring(rim, top, .48f, 215);
                    for (int j = 0; j < 3 && i > 0; j++)
                    {
                        int a = start + 4 * (i - 1) + j;
                        Tri(a, a + 1, a + 4);
                        Tri(a + 4, a + 1, a + 5);
                    }
                }
                int cap = Points.Count;
                Add(center + Vector3.up * (.93f * h), new Vector2(.25f, .75f), 192);
                for (int i = 0; i < n; i++)
                {
                    var edge = Points[start + i * 4 + 3];
                    var axis = new Vector2(edge.x - center.x, edge.z - center.z) / r;
                    Add(edge, new Vector2(.25f, .75f) + axis * .335f, 148);
                    Add(Vector3.Lerp(edge, Points[cap], .115f), new Vector2(.25f, .75f) + axis * .293f, 211);
                    int a = cap + 1 + i * 2, b = cap + 1 + (i + 1) % n * 2;
                    Tri(a, a + 1, b);
                    Tri(b, a + 1, b + 1);
                    Tri(cap, b + 1, a + 1);
                }
            }

            // Keep the silhouette of each broken tip and the original lean.
            // Split a long face into nine, using the same tangent on both UV islands.
            internal void Log(Vector3[] p, Vector2[] uv, Bounds bounds)
            {
                var normals = new Dictionary<Vector3, Vector3>();
                for (int i = 0; i < p.Length; i += 3)
                {
                    var normal = Vector3.Cross(p[i + 1] - p[i], p[i + 2] - p[i]).normalized;
                    for (int j = i; j < i + 3; j++)
                    {
                        normals.TryGetValue(p[j], out var sum);
                        normals[p[j]] = sum + normal;
                    }
                }
                for (int i = 0; i < p.Length; i += 3)
                {
                    var a = p[i];
                    var b = p[i + 1];
                    var c = p[i + 2];
                    var mid = (uv[i] + uv[i + 1] + uv[i + 2]) / 3;
                    bool end = mid.x < .30f;
                    int n = p.Length == 30 ? 1 : 3;
                    int start = Points.Count;
                    int At(int j, int k) => start + j * (n + 1) - j * (j - 1) / 2 + k;
                    for (int j = 0; j <= n; j++)
                        for (int k = 0; k <= n - j; k++)
                        {
                            float y = (float)j / n, z = (float)k / n, x = 1 - y - z;
                            var q = a * x + b * y + c * z;
                            Vector3 Push(Vector3 v)
                            {
                                var normal = normals[v].normalized;
                                return normal * Vector3.Dot(v - q, normal);
                            }
                            var shift = Vector3.ClampMagnitude((Push(a) * x + Push(b) * y + Push(c) * z) * .47f, .109f);
                            var st = uv[i] * x + uv[i + 1] * y + uv[i + 2] * z;
                            float grain = Mathf.PerlinNoise(27 + q.x * 1.7f + q.y, 13 + q.z * 1.7f);
                            float exposure = Mathf.InverseLerp(bounds.min.y, bounds.max.y, q.y);
                            Vector2 sample;
                            if (!end)
                                sample = new Vector2(st.x * 1.56f, Mathf.Clamp(.053f + st.y * .394f, .018f, .481f));
                            else if (mid.y > .4f)
                                sample = new Vector2(.25f, .75f) + Vector2.ClampMagnitude((st - new Vector2(.15f, .527f)) * 1.62f, .225f);
                            else
                                sample = new Vector2(.51f + Mathf.Repeat(st.x * 1.2f, .47f), .52f + .46f * Mathf.Clamp01(st.y * 2));
                            var axis = Vector3.Scale(q - bounds.center, new Vector3(
                                bounds.size.x > bounds.size.z ? 0 : 1, 1, bounds.size.z >= bounds.size.x ? 0 : 1));
                            float ridge = Mathf.Clamp01(bounds.size.y * .5f) * (grain - .5f) * .164f;
                            Add(q + shift + axis.normalized * ridge, sample, 135 + exposure * 56 + grain * 31);
                            if (j + k == n)
                                continue;
                            Tri(At(j, k), At(j + 1, k), At(j, k + 1));
                            if (j + k + 1 < n)
                                Tri(At(j + 1, k), At(j + 1, k + 1), At(j, k + 1));
                        }
                }
            }

            internal Mesh Build(SceneDetailLayer owner)
            {
                var mesh = owner.Own(new Mesh());
                mesh.name = "枯木";
                mesh.indexFormat = Points.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(Points);
                mesh.SetUVs(0, UV);
                mesh.SetColors(Tones);
                mesh.SetTriangles(Faces, 0);
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        private bool SculptTimber(SceneDetailLayer owner, PolFile pol, string key, bool stump, Texture2D atlas)
        {
            var batches = new Dictionary<Vector2Int, Timber>();
            int parts = 0;
            foreach (var node in pol.Meshes)
                foreach (var part in node.Textures)
                {
                    var names = part.Material.TextureFileNames;
                    int slot = names.Length == 1 ? 0 : 1;
                    if (names.Length <= slot || !string.Equals(key, names[slot], StringComparison.OrdinalIgnoreCase))
                        continue;
                    var indices = part.GameBoxTriangles;
                    if ((stump ? indices.Length != 285 : indices.Length is not (279 or 30)) || ++parts > 512)
                        return false;
                    var p = Array.ConvertAll(indices, i => node.VertexInfo.GameBoxPositions[i].ToUnityPosition());
                    var bounds = new Bounds(p[0], Vector3.zero);
                    foreach (var pt in p)
                        bounds.Encapsulate(pt);
                    if (bounds.size.y < .1f || bounds.size.y > 5 || (stump && Mathf.Min(bounds.size.x, bounds.size.z) < .2f))
                        return false;
                    var cell = new Vector2Int(Mathf.FloorToInt(bounds.center.x / 32), Mathf.FloorToInt(bounds.center.z / 32));
                    if (!batches.TryGetValue(cell, out var batch))
                        batches.Add(cell, batch = new Timber());
                    if (stump)
                        batch.Stump(bounds);
                    else
                        batch.Log(p, Array.ConvertAll(indices, i => node.VertexInfo.Uvs[slot][i].ToUnityVector2()), bounds);
                }
            if (parts == 0)
                return false;
            var mat = owner.CreateMaterial("Grove");
            mat.EnableKeyword("PAL3_CANOPY");
            mat.SetTexture("_Sprays", atlas);
            mat.SetFloat("_LeafShade", 0);
            foreach (var batch in batches.Values)
            {
                var go = new GameObject("枯木 " + key);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = batch.Build(owner);
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                SculptFaces += batch.Faces.Count / 3;
                Count++;
            }
            return true;
        }
    }
}
