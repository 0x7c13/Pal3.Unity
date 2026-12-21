// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using Rendering.Renderer;
    using UnityEngine;

    internal sealed class SceneFinishes
    {
        // FIN3 appends four 16-byte surface descriptions to the FIN2 data in a
        // single point-filtered R8 control. The result still uses just one mip chain.
        private const int CellCount = 16 * 16;
        internal const int TrackBytes = CellCount + 2 * 32 * 32;
        internal const int ControlBytes = TrackBytes + 64;
        private const int MaxSources = 64;
        internal const int Budget = 20 * 1024 * 1024;

        private readonly Dictionary<string, (int Offset, int Rank)> _index = new(StringComparer.OrdinalIgnoreCase);
        private readonly byte[] _table;
        private readonly byte[] _grain;

        private SceneFinishes(byte[] table, byte[] grain)
        {
            _table = table;
            _grain = grain;
        }

        internal static Dictionary<string, SceneFinishes> Read(byte[] table, byte[] grain)
        {
            using var input = new BinaryReader(new MemoryStream(table));
            var stream = input.BaseStream;
            if (grain.Length != 256 * 256 * 4 || table.Length < 6 || input.ReadUInt32() != 0x334e4946)
            {
                throw new InvalidDataException("无效建筑材质分区表");
            }
            int count = input.ReadUInt16();
            if (count == 0 || count > 6144 || count * (ControlBytes + 4) + 6 >= table.Length)
            {
                throw new InvalidDataException("建筑分区记录缺失");
            }
            for (int i = 0; i < count; i++)
            {
                int w = input.ReadUInt16();
                int h = input.ReadUInt16();
                if (w is < 64 or > 1024 || h is < 64 or > 1024)
                {
                    throw new InvalidDataException("建筑原材质尺寸错误");
                }
                for (int j = 0; j < CellCount; j++)
                {
                    if (table[stream.Position + j] > 7)
                    {
                        throw new InvalidDataException("未知建筑表面类型");
                    }
                }
                for (int j = TrackBytes; j < ControlBytes; j += 16)
                {
                    int k = (int)stream.Position + j;
                    if (table[k] > 7 || (table[k] != 0 &&
                        (table[k + 3] <= table[k + 1] || table[k + 4] <= table[k + 2] || table[k + 5] < 8 || table[k + 6] < 8)))
                    {
                        throw new InvalidDataException("无效建筑材质样式或分区");
                    }
                }
                stream.Position += ControlBytes;
            }
            var maps = new Dictionary<string, SceneFinishes>(StringComparer.OrdinalIgnoreCase);
            string Name()
            {
                int n = input.ReadByte();
                if (n == 0 || n > table.Length - stream.Position)
                {
                    throw new InvalidDataException("建筑材质名错误");
                }
                return Encoding.UTF8.GetString(input.ReadBytes(n));
            }
            while (stream.Position < table.Length)
            {
                if (table.Length - stream.Position < 3)
                {
                    throw new InvalidDataException("缺少建筑材质索引");
                }
                int entries = input.ReadUInt16();
                var result = new SceneFinishes(table, grain);
                if (entries is < 1 or > 1024 || !maps.TryAdd(Name(), result))
                {
                    throw new InvalidDataException("建筑材质索引无效");
                }
                for (int i = 0; i < entries; i++)
                {
                    if (table.Length - stream.Position < 5)
                    {
                        throw new InvalidDataException("建筑材质表被截断");
                    }
                    int id = input.ReadUInt16();
                    int rank = input.ReadUInt16();
                    if (id >= count || !result._index.TryAdd(Name(), (6 + id * (ControlBytes + 4), rank)))
                    {
                        throw new InvalidDataException("无效建筑材质引用");
                    }
                }
            }
            return maps;
        }

        // Count the full mip chain, including non-square maps. Choose stable
        // resolutions once per room; a camera pan never evicts another surface.
        internal static int Bytes(int w, int h)
        {
            int total = 0;
            while (w > 1 || h > 1)
            {
                total += w * h;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            return total + 1;
        }

        internal sealed class Surface
        {
            public Texture Source;
            public int Rank;
            public int Offset;
            public int Scale;
            public Vector4[] Patterns;
            public Texture2D Control;
            public RenderTexture Detail;
            public readonly List<Material> Bindings = new();
        }

        internal Cache Bake(SceneDetailLayer owner, PolyModelRenderer model, IEnumerable<Material> materials)
        {
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) || !SystemInfo.SupportsTextureFormat(TextureFormat.R8))
            {
                return null;
            }
            var sources = new Dictionary<Texture, Surface>();
            foreach (var pair in model.SourceTextures)
            {
                if (!_index.TryGetValue(pair.Key, out var entry) || pair.Value?.NativeObject is not Texture t ||
                    BitConverter.ToUInt16(_table, entry.Offset) != t.width || BitConverter.ToUInt16(_table, entry.Offset + 2) != t.height)
                {
                    continue;
                }
                sources.TryAdd(t, new Surface { Source = t, Rank = entry.Rank, Offset = entry.Offset + 4 });
            }
            var targets = materials.Where(m => m.IsKeywordEnabled("PAL3_MASONRY") && sources.ContainsKey(m.mainTexture)).ToList();
            var ordered = targets.Select(m => sources[m.mainTexture]).Distinct().OrderByDescending(s => s.Rank).Take(MaxSources).ToArray();
            int available = Budget - _grain.Length;
            int limit = Math.Min(SystemInfo.maxTextureSize, 1024);
            foreach (var s in ordered)
            {
                Resize(s, 2, limit, ref available);
            }
            // Give ordinary finishes their 2x fallback first. Spend only the
            // remainder on full colour replacements, then on higher resolution.
            if (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32))
            {
                foreach (var s in ordered.Where(s => s.Scale > 0 && _table[s.Offset + TrackBytes] != 0)
                    .OrderByDescending(s => _table[s.Offset + TrackBytes + 13]))
                {
                    int extra = 3 * Bytes(s.Source.width * s.Scale, s.Source.height * s.Scale);
                    if (extra > available)
                    {
                        continue;
                    }
                    s.Patterns = new Vector4[16];
                    for (int j = 0; j < s.Patterns.Length; j++)
                    {
                        int k = s.Offset + TrackBytes + 4 * j;
                        s.Patterns[j] = new Vector4(_table[k], _table[k + 1], _table[k + 2], _table[k + 3]);
                    }
                    available -= extra;
                }
            }
            var upgrades = ordered.OrderByDescending(s => _table[s.Offset + TrackBytes + 13]).ToArray();
            foreach (var s in upgrades)
            {
                Resize(s, 3, limit, ref available);
            }
            foreach (var s in upgrades)
            {
                Resize(s, 4, limit, ref available);
            }
            if (!ordered.Any(s => s.Scale != 0))
            {
                return null;
            }
            var cache = new Cache();
            cache.Build(owner, ordered, targets, sources, _grain, _table);
            return cache;
        }

        private static void Resize(Surface surface, int scale, int limit, ref int available)
        {
            int w = surface.Source.width;
            int h = surface.Source.height;
            int previous = surface.Scale;
            if (scale * Math.Max(w, h) > limit || (scale > 2 && previous != scale - 1))
            {
                return;
            }
            int cost = previous == 0
                ? Bytes(w * scale, h * scale) + ControlBytes
                : (Bytes(w * scale, h * scale) - Bytes(w * previous, h * previous)) * (surface.Patterns == null ? 1 : 4);
            if (cost <= available)
            {
                surface.Scale = scale;
                available -= cost;
            }
        }

        internal sealed class Cache
        {
            private readonly List<Surface> _maps = new();
            private Material _filter;

            internal int Count => _maps.Count;

            internal void Build(SceneDetailLayer owner, Surface[] ordered, List<Material> targets, Dictionary<Texture, Surface> sources, byte[] grain, byte[] table)
            {
                _filter = owner.CreateMaterial("Reconstruct");
                var brush = owner.Own(new Texture2D(256, 256, TextureFormat.RGBA32, false, true));
                brush.SetPixelData(grain, 0);
                brush.Apply(false, true);
                _filter.SetTexture("_Brush", brush);
                foreach (var s in ordered)
                {
                    if (s.Scale < 2)
                    {
                        continue;
                    }
                    s.Control = owner.Own(new Texture2D(32, ControlBytes / 32, TextureFormat.R8, false, true)
                    {
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    });
                    s.Control.SetPixelData(table, 0, s.Offset);
                    s.Control.Apply(false, true);
                    s.Detail = owner.Own(new RenderTexture(s.Source.width * s.Scale, s.Source.height * s.Scale, 0, s.Patterns == null ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                    {
                        name = "Architectural relief " + s.Source.name,
                        wrapModeU = s.Source.wrapModeU,
                        wrapModeV = s.Source.wrapModeV,
                        useMipMap = true,
                        autoGenerateMips = true,
                        filterMode = FilterMode.Trilinear,
                        anisoLevel = 2
                    });
                    if (Render(s))
                    {
                        _maps.Add(s);
                    }
                }
                foreach (var material in targets)
                {
                    var surface = sources[material.mainTexture];
                    if (surface.Detail != null && surface.Detail.IsCreated())
                    {
                        surface.Bindings.Add(material);
                        Bind(material, surface, true);
                    }
                }
            }

            private static void Bind(Material material, Surface surface, bool ready)
            {
                bool paint = surface.Patterns != null;
                if (paint)
                {
                    material.mainTexture = ready ? surface.Detail : surface.Source;
                }
                else
                {
                    material.SetTexture("_Finish", ready ? surface.Detail : null);
                }
                string keyword = paint ? "PAL3_PAINT" : "PAL3_CRAFT";
                material.DisableKeyword(ready ? "PAL3_MASONRY" : keyword);
                material.EnableKeyword(ready ? keyword : "PAL3_MASONRY");
            }

            internal static void Composite(Material filter, Surface surface)
            {
                filter.SetTexture("_Regions", surface.Control);
                filter.SetFloat("_Paint", surface.Patterns == null ? 0 : 1);
                if (surface.Patterns != null)
                {
                    filter.SetVectorArray("_Patterns", surface.Patterns);
                }
                Graphics.Blit(surface.Source, surface.Detail, filter);
            }

            private bool Render(Surface surface)
            {
                if (!surface.Detail.Create())
                {
                    return false;
                }
                var previous = RenderTexture.active;
                try
                {
                    Composite(_filter, surface);
                    return true;
                }
                finally
                {
                    RenderTexture.active = previous;
                }
            }

            internal void Restore()
            {
                foreach (var surface in _maps)
                {
                    if (surface.Detail.IsCreated())
                    {
                        continue;
                    }
                    bool ready = surface.Source != null && Render(surface);
                    foreach (var material in surface.Bindings)
                    {
                        if (material == null)
                        {
                            continue;
                        }
                        Bind(material, surface, ready);
                    }
                }
            }
        }
    }
}
