// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal static class LandRefine
    {
        private static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);

        internal static Mesh Build(SceneDetailLayer owner, Mesh source, List<(int A, int B, Vector3 Point)> splits, uint[] paint, LandRim[] rims, bool paintEnabled)
        {
            if (owner == null || source == null || !source.isReadable || source.subMeshCount != 1
                || source.GetTopology(0) != MeshTopology.Triangles || splits == null
                || (splits.Count == 0 && paint.Length == 0 && rims.Length == 0) || splits.Count > 5000)
            {
                return null;
            }

            int count = source.vertexCount;
            foreach (uint sample in paint)
            {
                if ((ushort)sample >= count)
                {
                    return null;
                }
            }
            int capacity = count + splits.Count + rims.Length * LandRim.Vertices;
            if (splits.Count == 0 && rims.Length == 0)
            {
                var painted = owner.Own(Object.Instantiate(source));
                ApplyMask(painted);
                painted.UploadMeshData(true);
                return painted;
            }
            var indices = source.GetTriangles(0);
            if (count < 3 || indices.Length == 0 || indices.Length % 3 != 0
                || (capacity > ushort.MaxValue && !SystemInfo.supports32bitsIndexBuffer))
            {
                return null;
            }

            var points = new List<Vector3>(capacity);
            var normals = new List<Vector3>(capacity);
            var uv = new List<Vector2>(capacity);
            var light = new List<Vector2>(capacity);
            var colors = new List<Color>();
            source.GetVertices(points);
            source.GetNormals(normals);
            source.GetUVs(0, uv);
            source.GetUVs(1, light);
            source.GetColors(colors);
            if (points.Count != count || !Complete(normals.Count) || !Complete(uv.Count)
                || !Complete(light.Count) || !Complete(colors.Count))
            {
                return null;
            }

            // Keep separate copies where a texture or lightmap seam divides one physical edge.
            var edges = new Dictionary<(int, int), int>(splits.Count);
            foreach (var (a, b, point) in splits)
            {
                if ((uint)a >= count || (uint)b >= count || a == b
                    || !float.IsFinite(point.sqrMagnitude) || (point - (points[a] + points[b]) * .5f).sqrMagnitude > .69f * .69f
                    || !edges.TryAdd(Pair(a, b), points.Count))
                {
                    return null;
                }
                points.Add(point);
                if (uv.Count != 0)
                {
                    uv.Add((uv[a] + uv[b]) * .5f);
                }
                if (light.Count != 0)
                {
                    light.Add((light[a] + light[b]) * .5f);
                }
                if (colors.Count != 0)
                {
                    colors.Add((colors[a] + colors[b]) * .5f);
                }
            }

            var uses = new int[splits.Count];
            var relief = new Vector3[splits.Count];
            var triangles = new List<int>(indices.Length + 6 * splits.Count + 54 * rims.Length);
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i];
                int b = indices[i + 1];
                int c = indices[i + 2];
                if ((uint)a >= count || (uint)b >= count || (uint)c >= count)
                {
                    return null;
                }

                int u = Find(a, b);
                int v = Find(b, c);
                int w = Find(c, a);
                if (u < 0 && v < 0 && w < 0)
                {
                    Append(a, b, c);
                    continue;
                }

                // Cyclic rotation preserves winding and puts cuts on AB first, then BC.
                while (u < 0 || (v < 0 && w >= 0))
                {
                    (a, b, c) = (b, c, a);
                    (u, v, w) = (v, w, u);
                }

                var original = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                if (v < 0)
                {
                    if (!Emit(a, u, c) || !Emit(u, b, c))
                    {
                        return null;
                    }
                }
                else if (w < 0)
                {
                    bool shortAV = (points[a] - points[v]).sqrMagnitude <= (points[u] - points[c]).sqrMagnitude;
                    if (!Emit(u, b, v) || !(shortAV
                        ? Emit(a, u, v) && Emit(a, v, c)
                        : Emit(a, u, c) && Emit(u, v, c)))
                    {
                        return null;
                    }
                }
                else if (!Emit(a, u, w) || !Emit(u, b, v) || !Emit(w, v, c) || !Emit(u, v, w))
                {
                    return null;
                }

                bool Emit(int x, int y, int z)
                {
                    var face = Vector3.Cross(points[y] - points[x], points[z] - points[x]);
                    float area = Vector3.Dot(original, face);
                    if (!float.IsFinite(area) || area <= .09f * original.sqrMagnitude ||
                        area <= .65f * original.magnitude * face.magnitude)
                    {
                        return false;
                    }
                    Append(x, y, z);
                    var unit = face.normalized;
                    Accumulate(x, unit);
                    Accumulate(y, unit);
                    Accumulate(z, unit);
                    return true;
                }
            }

            for (int i = 0; i < splits.Count; i++)
            {
                if (uses[i] == 0 || uses[i] > 2)
                {
                    return null;
                }
                if (normals.Count != 0)
                {
                    var split = splits[i];
                    var smooth = (normals[split.A] + normals[split.B]).normalized;
                    var detail = relief[i].normalized;
                    // At seams only one side is visible to this index. Keep authored smoothing there.
                    if (smooth == Vector3.zero)
                    {
                        smooth = detail;
                    }
                    else if (uses[i] == 2 && Vector3.Dot(detail, smooth) > 0f)
                    {
                        smooth = Vector3.Lerp(smooth, detail, .35f).normalized;
                    }
                    normals.Add(smooth);
                }
            }

            foreach (var rim in rims)
            {
                if (!rim.Append(count, points, normals, uv, light, colors, triangles))
                {
                    return null;
                }
            }
            var mesh = owner.Own(new Mesh());
            if (capacity > ushort.MaxValue)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }
            mesh.SetVertices(points);
            mesh.SetTriangles(triangles, 0);
            if (normals.Count > 0)
            {
                mesh.SetNormals(normals);
            }
            else
            {
                mesh.RecalculateNormals();
            }
            if (uv.Count > 0)
            {
                mesh.SetUVs(0, uv);
            }
            if (light.Count > 0)
            {
                mesh.SetUVs(1, light);
            }
            if (colors.Count > 0)
            {
                mesh.SetColors(colors);
            }
            if (paintEnabled && (paint.Length != 0 || rims.Length > 0))
            {
                ApplyMask(mesh);
            }
            mesh.UploadMeshData(true);
            return mesh;

            void ApplyMask(Mesh target)
            {
                var mask = new Vector3[capacity];
                foreach (uint sample in paint)
                {
                    int index = (ushort)sample;
                    mask[index] = new Vector3(((sample >> 16) & 255) / 255f, (sample >> 24) / 255f, 3);
                }
                for (int i = 0; i < splits.Count; i++)
                {
                    var (a, b, _) = splits[i];
                    mask[count + i] = Vector3.Min(mask[a], mask[b]);
                }
                int cursor = count + splits.Count;
                foreach (var rim in rims)
                {
                    for (int column = 0; column < 4; column++)
                    {
                        var edge = Vector3.Lerp(mask[rim.A], mask[rim.B], column / 3f);
                        mask[cursor++] = edge;
                        for (int row = 1; row < 4; row++)
                        {
                            mask[cursor++] = rim.Wall
                                ? Vector3.Lerp(new Vector3(.46f, .42f, 3), edge, row / 3f)
                                : Vector3.Lerp(edge, new Vector3(.5f, .48f, 3), row / 3f);
                        }
                    }
                }
                target.SetUVs(2, mask);
            }

            bool Complete(int length) => length == 0 || length == count;

            int Find(int a, int b)
            {
                if (!edges.TryGetValue(Pair(a, b), out int index))
                {
                    return -1;
                }
                uses[index - count]++;
                return index;
            }

            void Append(int a, int b, int c)
            {
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }

            void Accumulate(int index, Vector3 normal)
            {
                if (index >= count)
                {
                    relief[index - count] += normal;
                }
            }
        }
    }
}
