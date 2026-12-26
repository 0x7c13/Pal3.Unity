// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Rendering;

    // A CVD stream owns its whole section. Some POLs (Z34 and M07/2)
    // instead fold the lip and the falling sheet into the pool mesh.
    internal sealed class Waterfall : IDisposable
    {
        private readonly MeshRenderer _renderer;
        private readonly Material[] _original;
        private readonly Mesh _mesh;
        private readonly int[] _indices;
        private Material _material;
        private HashSet<WaterImpact> _receivers;
        private WaterImpact _curtainImpact;

        private Waterfall(MeshRenderer renderer, Material material, Mesh mesh = null, int[] indices = null)
        {
            _renderer = renderer;
            _original = renderer.sharedMaterials;
            _material = material;
            _mesh = mesh;
            _indices = indices;
        }

        internal static bool IsFlowTexture(string name) =>
            string.Equals(name, "pobu2.tga", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "pobu.tga", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "shui 11.tga", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "w0001.tga", StringComparison.OrdinalIgnoreCase);

        internal static Waterfall ForStream(MeshRenderer renderer, Mesh mesh, in WaterLook look, WaterSurfaceRegistry registry)
        {
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            if (mesh.bounds.size.y < .1f || WaterSurfaceCandidate.TryAnalyzeHorizontalGeometry(vertices, triangles, out _))
                return null;

            Material material = Create(renderer, look.Water, look.Sky, false);
            if (material == null)
                return null;

            material.mainTexture = renderer.sharedMaterial.mainTexture;
            // CVD only animates UV0. Keep the travel and splash ranges of each
            // disconnected tier in UV1, even when several share one section.
            var levels = PoolLevels(renderer, registry);
            Vector2[] ranges = StreamRanges(vertices, triangles, levels.Keys);
            var waterfall = new Waterfall(renderer, material, mesh);
            waterfall.AddContacts(vertices, triangles, ranges, levels);
            mesh.uv2 = ranges;
            renderer.sharedMaterials = new[] { material };
            return waterfall;
        }

        // Original CVD sheets often extend below the pool. Find the waterline
        // in section space once, including the stacked pools of Shu Mountain.
        private static Dictionary<float, WaterSurfaceCandidate> PoolLevels(MeshRenderer stream, WaterSurfaceRegistry registry)
        {
            var levels = new Dictionary<float, WaterSurfaceCandidate>();
            Transform local = stream.transform;
            foreach (WaterSurfaceCandidate pool in registry.Candidates)
            {
                if (!pool.IsAlive || !pool.IsStatic || pool.Transform.root != local.root ||
                    !pool.Renderer.bounds.Intersects(stream.bounds))
                    continue;

                Matrix4x4 toStream = local.worldToLocalMatrix * pool.Transform.localToWorldMatrix;
                if (pool.Renderer.bounds.size.y < 0.05f)
                    levels[toStream.MultiplyPoint3x4(pool.Geometry.LocalCentroid).y] = pool;
                else
                {
                    Mesh mesh = pool.Renderer.GetComponent<MeshFilter>().sharedMesh;
                    foreach (Vector3 point in mesh.vertices)
                        levels[toStream.MultiplyPoint3x4(point).y] = pool;
                }
            }
            return levels;
        }

        private static Vector2[] StreamRanges(Vector3[] vertices, int[] triangles, Dictionary<float, WaterSurfaceCandidate>.KeyCollection levels)
        {
            // The CVD exporter duplicates vertices at triangle boundaries.
            var roots = new Dictionary<Vector3, int>();
            var parent = new int[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                roots.TryAdd(vertices[i], i);
                parent[i] = roots[vertices[i]];
            }

            int Root(int index)
            {
                while (index != parent[index])
                {
                    parent[index] = parent[parent[index]];
                    index = parent[index];
                }
                return index;
            }

            for (int i = 0; i < triangles.Length; i += 3)
            {
                int root = Root(triangles[i]);
                parent[Root(triangles[i + 1])] = root;
                parent[Root(triangles[i + 2])] = root;
            }

            var ranges = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
                ranges[i] = new Vector2(vertices[i].y, vertices[i].y);
            for (int i = 0; i < vertices.Length; i++)
            {
                int root = Root(i);
                ranges[root].x = Mathf.Min(ranges[root].x, vertices[i].y);
                ranges[root].y = Mathf.Max(ranges[root].y, vertices[i].y);
            }
            for (int i = 0; i < vertices.Length; i++)
            {
                if (parent[i] != i)
                    continue;
                float bottom = ranges[i].x;
                float limit = bottom + Mathf.Min(2.5f, (ranges[i].y - bottom) * 0.4f);
                foreach (float level in levels)
                {
                    if (level >= bottom && level < limit)
                    {
                        ranges[i].x = level;
                        limit = level;
                    }
                }
            }
            for (int i = 0; i < vertices.Length; i++)
                ranges[i] = ranges[Root(i)];
            return ranges;
        }

        private void AddContacts(Vector3[] vertices, IReadOnlyList<int> indices, Vector2[] ranges,
            Dictionary<float, WaterSurfaceCandidate> levels)
        {
            Transform local = _renderer.transform;
            for (int i = 0; i < indices.Count; i += 3)
            {
                Vector3 a = vertices[indices[i]];
                Vector3 b = vertices[indices[i + 1]];
                Vector3 c = vertices[indices[i + 2]];
                // Sort by height and intersect the two edges spanning the pool.
                if (a.y > b.y)
                    (a, b) = (b, a);
                if (b.y > c.y)
                    (b, c) = (c, b);
                if (a.y > b.y)
                    (a, b) = (b, a);

                WaterImpact impact = _curtainImpact;
                float height;
                float level;
                if (ranges != null)
                {
                    Vector2 range = ranges[indices[i]];
                    level = range.x;
                    // One continuous lip can branch to different pools. At a
                    // short branch, use the waterline just above its lower edge.
                    if (a.y > level + 0.35f && c.y - a.y > 0.6f)
                    {
                        float limit = a.y + 0.18f;
                        foreach (float candidate in levels.Keys)
                        {
                            if (candidate >= a.y && candidate < limit)
                            {
                                level = candidate;
                                limit = candidate;
                            }
                        }
                        if (level != range.x)
                        {
                            for (int j = 0; j < 3; j++)
                                ranges[indices[i + j]].x = level;
                        }
                    }
                    if (!levels.TryGetValue(level, out WaterSurfaceCandidate pool))
                        continue;

                    impact = pool.Impact;
                    height = (range.y - level) * Mathf.Abs(local.lossyScale.y);
                }
                else
                {
                    // The low edge of a POL curtain can be slightly uneven.
                    level = _mesh.bounds.min.y + 0.08f;
                    height = _renderer.bounds.size.y;
                }

                if (level < a.y || level >= c.y)
                    continue;

                Vector3 start = Vector3.Lerp(a, c, Mathf.InverseLerp(a.y, c.y, level));
                Vector3 end = level < b.y
                    ? Vector3.Lerp(a, b, Mathf.InverseLerp(a.y, b.y, level))
                    : Vector3.Lerp(b, c, Mathf.InverseLerp(b.y, c.y, level));
                impact.Add(this, local.TransformPoint(start), local.TransformPoint(end), height);
                if (ranges != null)
                    (_receivers ??= new()).Add(impact);
            }
        }

        internal static Waterfall SplitCurtain(MeshRenderer renderer, Material pool)
        {
            Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] vertices = mesh.vertices;
            int[] indices = mesh.triangles;
            var flat = new List<int>();
            var falling = new List<int>();
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = vertices[indices[i]];
                Vector3 n = Vector3.Cross(vertices[indices[i + 1]] - a, vertices[indices[i + 2]] - a);
                // Exclude sloping rivers and underwater domes.
                var target = n.y * n.y < .09f * n.sqrMagnitude ? falling : flat;
                target.Add(indices[i]);
                target.Add(indices[i + 1]);
                target.Add(indices[i + 2]);
            }
            if (falling.Count == 0 || flat.Count == 0)
                return null;

            Material material = Create(renderer, pool.GetColor("_WavePalette"), pool.GetColor("_WaterSky"), true);
            if (material == null)
                return null;

            var waterfall = new Waterfall(renderer, material, mesh, indices);
            float bottom = mesh.bounds.min.y;
            if (flat.Exists(index => vertices[index].y < bottom + 0.1f))
            {
                waterfall._curtainImpact = new WaterImpact();
                waterfall.AddContacts(vertices, falling, null, null);
                waterfall._curtainImpact.Apply(pool);
            }
            mesh.subMeshCount = 2;
            mesh.SetTriangles(flat, 0, false);
            mesh.SetTriangles(falling, 1, false);
            renderer.sharedMaterials = new[] { pool, material };
            return waterfall;
        }

        private static Material Create(MeshRenderer renderer, Color water, Color sky, bool solid)
        {
            Shader shader = Resources.Load<Shader>("Pal3Waterfall");
            if (shader == null || !shader.isSupported)
                return null;

            var material = new Material(shader) { hideFlags = HideFlags.DontSave };
            material.SetColor("_Water", water);
            material.SetColor("_Sky", sky);
            Bounds bounds = renderer.bounds;
            material.SetVector("_FlowBounds", new Vector4(bounds.min.y, bounds.size.y, 0, 0));
            Vector3 center = bounds.center;
            material.SetVector("_FlowOrigin", new Vector4(center.x, center.y, center.z,
                Mathf.Max(bounds.extents.x, bounds.extents.z)));
            if (solid)
            {
                material.SetFloat("_Solid", 1f);
                material.renderQueue = (int)RenderQueue.Geometry + 20;
            }
            return material;
        }

        public void Dispose()
        {
            if (_receivers != null)
            {
                foreach (WaterImpact receiver in _receivers)
                    receiver.Remove(this);
            }
            if (_curtainImpact != null)
            {
                if (_original[0] != null)
                {
                    _curtainImpact.Remove(this);
                    _curtainImpact.Apply(_original[0]);
                }
                _curtainImpact.Release();
            }

            if (_mesh != null && _indices == null)
                _mesh.uv2 = null;
            else if (_mesh != null)
            {
                _mesh.subMeshCount = 1;
                _mesh.SetTriangles(_indices, 0, false);
            }
            if (_renderer != null)
                _renderer.sharedMaterials = _original;
            WaterMaterialStyle.DestroyMaterial(ref _material);
        }
    }
}
