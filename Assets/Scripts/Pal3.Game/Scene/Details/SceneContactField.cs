// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using Unity.Collections;
    using Core.DataReader.Pol;
    using Engine.Extensions;
    using UnityEngine;

    internal sealed partial class SceneDetailTextures
    {
        private readonly List<(MeshRenderer renderer, Material original, Material detailed)> _surfaceBindings = new();
        private int _reliefCount;

        // Borrow mip zero from the scene-owned texture until Apply. Each field
        // is independent: a map with only a bank need not allocate margins.
        private struct ContactMap
        {
            private Texture2D _texture;
            private NativeArray<Color32> _pixels;

            internal Span<Color32> Pixels => _pixels.IsCreated ? _pixels.AsSpan() : default;

            internal Span<Color32> BeginStamp(SceneDetailLayer owner, int size)
            {
                if (!_pixels.IsCreated)
                {
                    _texture = owner.Own(new Texture2D(size, size, TextureFormat.RGBA32, false, true));
                    _texture.wrapMode = TextureWrapMode.Clamp;
                    _pixels = _texture.GetPixelData<Color32>(0);
                    _pixels.AsSpan().Clear();
                }
                return _pixels.AsSpan();
            }

            internal Texture2D Upload()
            {
                // SceneSurfaceDetail multiplies height gates (GA) by weights (RB).
                // Unity's shared black texture has zero weights on both channels.
                if (_texture == null)
                {
                    return Texture2D.blackTexture;
                }
                _pixels = default;
                _texture.Apply(false, true);
                return _texture;
            }
        }

        // Project only surveyed trunk bases and low bank edges. Height rejection
        // in the shader prevents darkening the floor above a creek.
        private static Texture2D ContactField(SceneDetailLayer owner, PolFile pol, SceneDetailProfile profile, out Texture2D seams, out Vector4 projection, out float heightStep)
        {
            const int size = 512;
            // Turf alone cannot form a seam. Keep the usual ground shader for
            // its soil noise, but avoid traversing the POL for two empty maps.
            if (!System.Array.Exists(profile.surfaces, s => s.style is -1 or >= 5 and <= 7 or 9 or 10))
            {
                projection = new Vector4(0, 0, 1f / 320f, 0);
                heightStep = .5f;
                seams = Texture2D.blackTexture;
                return seams;
            }

            // Preserve the original grid for small maps. Fit large or offset maps
            // to the same two textures with room for the widest trunk stamp.
            var fieldBounds = new Bounds(Vector3.zero, Vector3.zero);
            foreach (var node in pol.Meshes)
            {
                foreach (var part in node.Textures)
                {
                    var files = part.Material.TextureFileNames;
                    if (files.Length == 0 || files[^1] == null ||
                        profile.SurfaceFor(files[^1]).style is not (-1 or >= 5 and <= 10))
                    {
                        continue;
                    }
                    var positions = node.VertexInfo.GameBoxPositions;
                    foreach (int id in part.GameBoxTriangles)
                    {
                        fieldBounds.Encapsulate(positions[id].ToUnityPosition());
                    }
                }
            }
            fieldBounds.Expand(14f);
            float span = Mathf.Max(320f, Mathf.Max(fieldBounds.size.x, fieldBounds.size.z));
            float density = size / span;
            float step = Mathf.Max(.5f, fieldBounds.size.y / 254f);
            float x0 = Mathf.Clamp(0, fieldBounds.max.x - .5f * span, fieldBounds.min.x + .5f * span);
            float z0 = Mathf.Clamp(0, fieldBounds.max.z - .5f * span, fieldBounds.min.z + .5f * span);
            float y0 = Mathf.Clamp(0, fieldBounds.max.y - 127 * step, fieldBounds.min.y + 127 * step);
            projection = new Vector4(x0, z0, 1f / span, y0);
            heightStep = step;
            var contact = new ContactMap();
            var margins = new ContactMap();
            var sides = new Dictionary<(Vector3, Vector3), int>();
            void Stamp(Vector3 q, float radius, bool root, bool border = false)
            {
                var target = border ? margins.BeginStamp(owner, size) : contact.BeginStamp(owner, size);
                float x = size * .5f + (q.x - x0) * density;
                float y = size * .5f + (q.z - z0) * density;
                float r = radius * density;
                int right = Mathf.Min(size - 1, Mathf.CeilToInt(x + r));
                int top = Mathf.Min(size - 1, Mathf.CeilToInt(y + r));
                byte height = (byte)Mathf.Clamp(Mathf.RoundToInt((q.y - y0) / step + 128), 0, 255);
                for (int j = Mathf.Max(0, Mathf.FloorToInt(y - r)); j <= top; j++)
                    for (int i = Mathf.Max(0, Mathf.FloorToInt(x - r)); i <= right; i++)
                    {
                        float a = i + .5f - x, b = j + .5f - y;
                        float falloff = Mathf.Max(0, 1 - (a * a + b * b) / (r * r));
                        byte shade = (byte)(falloff * falloff * 255);
                        int index = j * size + i;
                        ref Color32 pixel = ref target[index];
                        if (root && pixel.r < shade)
                        {
                            pixel.r = shade;
                            pixel.g = height;
                        }
                        else if (!root && pixel.b < shade)
                        {
                            pixel.b = shade;
                            pixel.a = height;
                        }
                    }
            }
            // A texel holds proximity and Y for each of two independent seams.
            // Distinct height bands prevent a grassy bridge from tinting the stream below.
            void Side(Vector3 a, Vector3 b, Vector3 c, int style)
            {
                if (style == 9 && Mathf.Min(a.y, b.y) - c.y < .8f)
                    return;
                if (!sides.Remove((a, b), out int other) && !sides.Remove((b, a), out other))
                {
                    sides.Add((a, b), style);
                    return;
                }
                if (other == style || (style != 8 && other != 8))
                    return;
                bool ridge = style == 9 || other == 9;
                int steps = Mathf.Clamp(Mathf.CeilToInt((a - b).magnitude * 2.4f), 1, 128);
                for (int i = 0; i <= steps; i++)
                    Stamp(Vector3.Lerp(a, b, (float)i / steps), ridge ? 2.05f : 1.64f, ridge, true);
            }
            foreach (var node in pol.Meshes)
                foreach (var part in node.Textures)
                {
                    var files = part.Material.TextureFileNames;
                    if (files.Length == 0 || files[^1] == null)
                        continue;
                    int style = profile.SurfaceFor(files[^1]).style;
                    var indices = part.GameBoxTriangles;
                    var points = node.VertexInfo.GameBoxPositions;
                    if (style == -1 && indices.Length >= 24)
                    {
                        var bounds = new Bounds(points[indices[0]].ToUnityPosition(), Vector3.zero);
                        foreach (int id in indices)
                            bounds.Encapsulate(points[id].ToUnityPosition());
                        if (bounds.size.y < 1 || bounds.size.x > 19 || bounds.size.z > 19)
                            continue;
                        var sum = Vector3.zero;
                        int n = 0;
                        foreach (int id in indices)
                        {
                            var v = points[id].ToUnityPosition();
                            if (v.y <= bounds.min.y + .36f)
                            {
                                sum += v;
                                n++;
                            }
                        }
                        if (n > 0)
                            Stamp(sum / n, Mathf.Clamp(bounds.size.y * .44f, 1.48f, 4.6f), true);
                    }
                    if (style is >= 5 and <= 10)
                    {
                        for (int j = 0; j < indices.Length; j += 3)
                        {
                            var a = points[indices[j]].ToUnityPosition();
                            var b = points[indices[j + 1]].ToUnityPosition();
                            var c = points[indices[j + 2]].ToUnityPosition();
                            Side(a, b, c, style);
                            Side(b, c, a, style);
                            Side(c, a, b, style);
                        }
                    }
                    if (style != 9)
                        continue;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        var a = points[indices[i]].ToUnityPosition();
                        var b = points[indices[i + 1]].ToUnityPosition();
                        var c = points[indices[i + 2]].ToUnityPosition();
                        if (a.y > c.y)
                            (a, c) = (c, a);
                        if (b.y > c.y)
                            (b, c) = (c, b);
                        if (c.y - Mathf.Max(a.y, b.y) < 1 || Mathf.Abs(b.y - a.y) > 1.5f)
                            continue;
                        int steps = Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(a, b) * 1.6f), 1, 128);
                        for (int k = 0; k <= steps; k++)
                            Stamp(Vector3.Lerp(a, b, (float)k / steps), 2.5f, false);
                    }
                }
            var pixels = contact.Pixels;
            var fade = margins.Pixels;
            if (pixels.IsEmpty && fade.IsEmpty)
            {
                seams = Texture2D.blackTexture;
                return seams;
            }

            // Only unpaired edges remain. A neighbouring painted surface may
            // not sample either field. Bring both back to neutral at the seam
            // without touching the original paint, lighting or real shadows.
            foreach (var ((a, b), style) in sides)
            {
                if (style is not (>= 5 and <= 8 or 10))
                {
                    continue;
                }
                var start = new Vector2(a.x - x0, a.z - z0) * density + Vector2.one * (size * .5f - .5f);
                var delta = new Vector2(b.x - a.x, b.z - a.z) * density;
                if (delta.sqrMagnitude < .001f)
                {
                    continue;
                }
                int steps = Mathf.CeilToInt(delta.magnitude);
                for (int k = 0; k <= steps; k++)
                {
                    float t = (float)k / steps;
                    var point = start + delta * t;
                    float elevation = Mathf.Lerp(a.y, b.y, t) - y0;
                    int x = Mathf.RoundToInt(point.x);
                    int y = Mathf.RoundToInt(point.y);
                    for (int j = Mathf.Max(0, y - 3); j <= Mathf.Min(size - 1, y + 3); j++)
                    {
                        for (int i = Mathf.Max(0, x - 3); i <= Mathf.Min(size - 1, x + 3); i++)
                        {
                            int index = j * size + i;
                            if ((pixels.IsEmpty || (pixels[index].r | pixels[index].b) == 0) &&
                                (fade.IsEmpty || (fade[index].r | fade[index].b) == 0))
                            {
                                continue;
                            }
                            float distance = (new Vector2(i, j) - point).magnitude;
                            byte limit = (byte)(255 * Mathf.SmoothStep(0, 1, (distance - 1) * .5f));
                            if (!pixels.IsEmpty)
                            {
                                LimitContact(ref pixels[index], limit, elevation, step);
                            }
                            if (!fade.IsEmpty)
                            {
                                LimitContact(ref fade[index], limit, elevation, step);
                            }
                        }
                    }
                }
            }
            seams = margins.Upload();
            return contact.Upload();
        }

        private static void LimitContact(ref Color32 texel, byte limit, float elevation, float step)
        {
            // Clamp rather than multiply so repeated samples and corners have
            // identical falloff. Keep unrelated stamps on stacked floors intact.
            if (texel.r > limit && Mathf.Abs((texel.g - 128) * step - elevation) < 1.6f)
            {
                texel.r = limit;
            }
            if (texel.b > limit && Mathf.Abs((texel.a - 128) * step - elevation) < 1.6f)
            {
                texel.b = limit;
            }
        }
    }
}
