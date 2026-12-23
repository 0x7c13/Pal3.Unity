// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System.Collections.Generic;
    using Unity.Collections;
    using Engine.Extensions;
    using UnityEngine;

    // Rasterize the intersections once per receiving pool. The water shader
    // clips foam to the actual surface, including the separate tiers of Q02.
    internal sealed class WaterImpact
    {
        private const float Radius = 4f;
        private readonly List<(Waterfall Source, Vector2 A, Vector2 B, float Level, float Strength)> _lines = new();
        private Texture2D _map;
        private bool _dirty;

        internal void Add(Waterfall source, Vector3 start, Vector3 end, float height)
        {
            if (new Vector2(start.x - end.x, start.z - end.z).sqrMagnitude < 0.0001f)
                return;

            _lines.Add((source, new Vector2(start.x, start.z), new Vector2(end.x, end.z),
                start.y, Mathf.InverseLerp(2f, 24f, height)));
            _dirty = true;
        }

        internal void Remove(Waterfall source)
        {
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                if (_lines[i].Source != source)
                    continue;

                _lines.RemoveAt(i);
                _dirty = true;
            }
        }

        internal void Release()
        {
            if (_map != null)
                _map.Destroy();
            _map = null;
            _dirty = _lines.Count > 0;
        }

        internal void Apply(Material pool)
        {
            if (!_dirty)
                return;

            Release();
            _dirty = false;
            if (_lines.Count == 0)
            {
                pool.SetVector("_ImpactRect", Vector4.zero);
                pool.SetTexture("_ImpactMap", null);
                return;
            }

            Vector2 min = _lines[0].A;
            Vector2 max = min;
            // The highest number of receiving tiers in either game is three.
            // Keep independent distances even where their footprints overlap.
            Vector4 heights = default;
            Vector4 scales = default;
            int tiers = 0;
            foreach (var line in _lines)
            {
                min = Vector2.Min(min, Vector2.Min(line.A, line.B));
                max = Vector2.Max(max, Vector2.Max(line.A, line.B));
                int tier = FindTier(heights, tiers, line.Level);
                if (tier == 4)
                    continue;
                if (tier == tiers)
                    heights[tiers++] = line.Level;
                scales[tier] = Mathf.Max(scales[tier], Mathf.Lerp(0.52f, 1f, line.Strength));
            }

            min -= Vector2.one * Radius;
            max += Vector2.one * Radius;
            Vector2 size = max - min;
            int width = Mathf.Min(512, Mathf.CeilToInt(size.x * 8f));
            int height = Mathf.Min(512, Mathf.CeilToInt(size.y * 8f));
            Vector2 step = new(size.x / width, size.y / height);
            bool single = tiers == 1 && SystemInfo.SupportsTextureFormat(TextureFormat.R8);
            TextureFormat format = single ? TextureFormat.R8 : TextureFormat.RGBA32;
            int stride = single ? 1 : 4;
            _map = new Texture2D(width, height, format, false, true)
            {
                name = "Waterfall contact",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            // Write directly into the upload buffer, avoiding a second 512² image.
            var pixels = _map.GetPixelData<byte>(0).AsSpan();
            pixels.Clear();
            foreach (var line in _lines)
            {
                // Only visit the narrow strip around this section. Overlapping
                // sheets share the nearest crest instead of adding brightness.
                int tier = FindTier(heights, tiers, line.Level);
                if (tier >= tiers)
                    continue;
                Vector2 a = line.A - min;
                Vector2 b = line.B - min;
                Vector2 lo = Vector2.Min(a, b) - Vector2.one * Radius;
                Vector2 hi = Vector2.Max(a, b) + Vector2.one * Radius;
                Vector2 axis = b - a;
                Vector2 projection = axis / axis.sqrMagnitude;
                int left = Mathf.Max(0, (int)(lo.x / step.x));
                int right = Mathf.Min(width, Mathf.CeilToInt(hi.x / step.x));
                int end = Mathf.Min(height, Mathf.CeilToInt(hi.y / step.y));
                for (int y = Mathf.Max(0, (int)(lo.y / step.y)); y < end; y++)
                {
                    float py = (y + 0.5f) * step.y - a.y;
                    int index = (y * width + left) * stride + tier;
                    for (int x = left; x < right; x++, index += stride)
                    {
                        float px = (x + 0.5f) * step.x - a.x;
                        float t = Mathf.Clamp01(px * projection.x + py * projection.y);
                        float dx = px - axis.x * t;
                        float dy = py - axis.y * t;
                        float squared = dx * dx + dy * dy;
                        if (squared >= Radius * Radius)
                            continue;

                        int value = Mathf.RoundToInt(255 * (1f - Mathf.Sqrt(squared) / Radius));
                        if (value > pixels[index])
                            pixels[index] = (byte)value;
                    }
                }
            }

            _map.Apply(false, true);
            pool.SetTexture("_ImpactMap", _map);
            pool.SetVector("_ImpactRect", new Vector4(min.x, min.y, 1f / size.x, 1f / size.y));
            pool.SetVector("_ImpactHeight", heights);
            pool.SetVector("_ImpactScale", scales);
            pool.SetFloat("_ImpactRadius", Radius);
        }

        private static int FindTier(Vector4 heights, int count, float y)
        {
            for (int i = 0; i < count; i++)
            {
                if (Mathf.Abs(heights[i] - y) < 0.15f)
                    return i;
            }
            return count;
        }
    }
}
