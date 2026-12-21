// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Engine.Extensions;
    using Rendering.Renderer;
    using UnityEngine;

    internal sealed partial class SceneDetailTextures
    {
        // Slice the static opaque POL once. Floors, eaves and galleries can occupy
        // several different heights over the same tile. Keep height in the field.
        private sealed class Shelter
        {
            private static readonly byte[] Coverage = CreateCoverage();

            private static byte[] CreateCoverage()
            {
                var result = new byte[256];
                for (int mask = 1; mask < result.Length; mask++)
                {
                    int hits = 0;
                    for (int bits = mask; bits != 0; bits &= bits - 1)
                    {
                        hits++;
                    }

                    result[mask] = (byte)((hits * 255 + 4) / 8);
                }

                return result;
            }

            private readonly Vector3 _origin;
            private readonly Vector3 _scale;
            private readonly Vector4 _step;
            private readonly Texture3D _walls;

            private Shelter(SceneDetailLayer owner, Bounds bounds, List<(Vector3 a, Vector3 b, Vector3 c)> faces)
            {
                bounds.Expand(8);
                var span = bounds.size;
                _origin = bounds.min;
                int limit = Mathf.Min(384, SystemInfo.maxTexture3DSize);
                int nx = Mathf.Clamp(Mathf.CeilToInt(span.x * 1.4f), 16, limit);
                int nz = Mathf.Clamp(Mathf.CeilToInt(span.z * 1.4f), 16, limit);
                int ny = Mathf.Clamp(Mathf.CeilToInt(span.y), 12, 56);
                const int budget = 3200000;
                if (nx * ny * nz > budget)
                {
                    float squeeze = Mathf.Sqrt((float)budget / (nx * ny * nz));
                    nx = Mathf.FloorToInt(nx * squeeze);
                    nz = Mathf.FloorToInt(nz * squeeze);
                }
                _scale = new Vector3(1 / span.x, 1 / span.y, 1 / span.z);
                // Unity resamples odd dimensions differently. Keep the original
                // mip chain there so the contact shadows do not shift.
                bool packed = ((nx | ny | nz) & 1) == 0;
                _step = new Vector4(span.x / nx, span.y / ny, span.z / nz, packed ? 0 : 1);
                // Keep the fine voxel grid for rasterization, packing 2x2x2
                // occupancy bits into one byte. Only the coarse levels are sampled.
                int width = packed ? nx / 2 : nx;
                int depth = packed ? nz / 2 : nz;
                int height = packed ? ny / 2 : ny;
                _walls = owner.Own(new Texture3D(width, depth, height, TextureFormat.R8, true)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    name = "POL enclosure"
                });
                // Borrow mip zero only until Apply; the texture owns this memory.
                var pixels = _walls.GetPixelData<byte>(0).AsSpan();
                pixels.Clear();
                var factor = new Vector3(nx / span.x, ny / span.y, nz / span.z);
                Vector3 Local(Vector3 p) => Vector3.Scale(p - _origin, factor) - Vector3.one * .5f;
                foreach (var (p, q, r) in faces)
                {
                    var a = Local(p);
                    var b = Local(q);
                    var c = Local(r);
                    if (a.y > b.y)
                        (a, b) = (b, a);
                    if (b.y > c.y)
                        (b, c) = (c, b);
                    if (a.y > b.y)
                        (a, b) = (b, a);
                    int first = Mathf.Clamp(Mathf.RoundToInt(a.y), 0, ny - 1);
                    int last = Mathf.Clamp(Mathf.RoundToInt(c.y), 0, ny - 1);
                    for (int y = first; y <= last; y++)
                    {
                        float level = Mathf.Clamp(y, a.y + .001f, c.y - .001f);
                        var u = Vector3.LerpUnclamped(a, c, (level - a.y) / (c.y - a.y));
                        var v = level < b.y ? Vector3.LerpUnclamped(a, b, (level - a.y) / (b.y - a.y)) :
                            Vector3.LerpUnclamped(b, c, (level - b.y) / (c.y - b.y));
                        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(u.x - v.x), Mathf.Abs(u.z - v.z)) * 1.2f));
                        var step = (v - u) / n;
                        for (int i = 0; i <= n; i++, u += step)
                        {
                            int x = Mathf.Clamp(Mathf.RoundToInt(u.x), 0, nx - 1);
                            int z = Mathf.Clamp(Mathf.RoundToInt(u.z), 0, nz - 1);
                            if (packed)
                            {
                                int bit = (x & 1) + 2 * (z & 1) + 4 * (y & 1);
                                pixels[x / 2 + width * (z / 2 + depth * (y / 2))] |= (byte)(1 << bit);
                            }
                            else
                            {
                                pixels[x + nx * (z + nz * y)] = 255;
                            }
                        }
                    }
                }

                if (packed)
                {
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        pixels[i] = Coverage[pixels[i]];
                    }
                }

                _walls.Apply(true, true);
            }

            internal void Bind(Material material)
            {
                material.EnableKeyword("PAL3_SHELTER");
                material.SetTexture("_Walls", _walls);
                material.SetVector("_FieldOrigin", _origin);
                material.SetVector("_FieldScale", _scale);
                material.SetVector("_FieldStep", _step);
            }

            internal static Shelter Prepare(SceneDetailLayer owner, PolyModelRenderer model, PolFile pol, SceneDetailProfile profile, Dictionary<Texture, float> styles)
            {
                var surfaces = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in model.SourceTextures)
                {
                    if (pair.Value?.NativeObject is not Texture tex || tex.width < 32 || tex.height < 32 ||
                        pair.Key.StartsWith("w00", StringComparison.OrdinalIgnoreCase) ||
                        profile.SurfaceFor(pair.Key).style < 0)
                        continue;
                    surfaces[pair.Key] = tex;
                }
                var faces = new List<(Vector3, Vector3, Vector3)>();
                var bounds = new Bounds();
                foreach (var node in pol.Meshes)
                    foreach (var part in node.Textures)
                    {
                        var files = part.Material.TextureFileNames;
                        if (part.BlendFlag != GameBoxBlendFlag.Opaque || files.Length == 0 || string.IsNullOrEmpty(files[^1]) ||
                            !surfaces.TryGetValue(files[^1], out var tex))
                            continue;
                        var xyz = node.VertexInfo.GameBoxPositions;
                        var indices = part.GameBoxTriangles;
                        float area = 0;
                        for (int i = 0; i < indices.Length; i += 3)
                        {
                            var a = xyz[indices[i]].ToUnityPosition();
                            var b = xyz[indices[i + 1]].ToUnityPosition();
                            var c = xyz[indices[i + 2]].ToUnityPosition();
                            var normal = Vector3.Cross(b - a, c - a);
                            float twice = normal.magnitude;
                            area += twice;
                            if (twice < .22f || Mathf.Abs(normal.y) > .966f * twice ||
                                Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - Mathf.Min(a.y, Mathf.Min(b.y, c.y)) < .33f ||
                                twice > 6000 || faces.Count >= 64000)
                                continue;
                            if (faces.Count == 0)
                                bounds = new Bounds(a, Vector3.zero);
                            bounds.Encapsulate(a);
                            bounds.Encapsulate(b);
                            bounds.Encapsulate(c);
                            faces.Add((a, b, c));
                        }
                        // Exclude tiny isolated props; explicit terrain recipes take precedence.
                        if (area >= 12)
                            styles.TryAdd(tex, 12);
                    }
                if (faces.Count < 6 || SystemInfo.maxTexture3DSize < 56 || !SystemInfo.supports3DTextures || !SystemInfo.SupportsTextureFormat(TextureFormat.R8))
                    return null;
                return new Shelter(owner, bounds, faces);
            }
        }
    }
}
