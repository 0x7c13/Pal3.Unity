// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using Core.DataReader.Scn;
    using Rendering.Renderer;
    using UnityEngine;
    using UnityEngine.Rendering;

    // Placements refer to the sorted kit names. Keep this kit separate so that
    // a changed flower shape cannot invalidate a map's grass scatter cache.
    internal sealed class HerbLibrary
    {
        internal readonly ScenePackModels Models;
        internal readonly Bed[] Beds;

        internal readonly struct Plant
        {
            internal readonly Vector3 Root;
            internal readonly float Scale;
            internal readonly byte Variant;
            internal readonly byte Angle;
            internal readonly byte Tone;

            internal Plant(BinaryReader reader, int variants)
            {
                Root = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                Scale = reader.ReadUInt16() / 1024f;
                Variant = reader.ReadByte();
                Angle = reader.ReadByte();
                Tone = reader.ReadByte();
                if (Variant >= variants || Scale is <= 0 or > 24 || !(Root.sqrMagnitude < 1e8f))
                {
                    throw new InvalidDataException("花草实例无效");
                }
            }
        }

        internal sealed class Bed
        {
            internal readonly Plant[] Plants;
            internal readonly int Faces;
            internal readonly Rect Region;

            internal Bed(BinaryReader reader, int variants)
            {
                Faces = reader.ReadInt32();
                Region = Rect.MinMaxRect(reader.ReadByte() / 255f, reader.ReadByte() / 255f, reader.ReadByte() / 255f, reader.ReadByte() / 255f);
                int count = reader.ReadUInt16();
                if (Faces is < 1 or > 250000 || count is < 1 or > 12000 || Region.width <= 0 || Region.height <= 0 || count * 17 > reader.BaseStream.Length - reader.BaseStream.Position)
                {
                    throw new InvalidDataException("花草区域无效");
                }
                Plants = new Plant[count];
                for (int i = 0; i < count; i++)
                {
                    Plants[i] = new Plant(reader, variants);
                }
            }
        }

        internal HerbLibrary(byte[] data, string[] rows)
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            if (reader.ReadInt32() != 1)
            {
                throw new InvalidDataException("未知花草库版本");
            }
            int length = reader.ReadInt32();
            if (length <= 0 || length > data.Length - 8)
            {
                throw new InvalidDataException("花草模型库长度无效");
            }
            Models = new ScenePackModels(reader.ReadBytes(length), null, null);
            foreach (var model in Models.Kit.Values)
            {
                model.IsHerb = true;
            }
            Beds = new Bed[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                string row = rows[i];
                if (row[(row.LastIndexOf('/') + 1)..] != i.ToString(CultureInfo.InvariantCulture))
                {
                    throw new InvalidDataException("花草索引不匹配");
                }
                Beds[i] = new Bed(reader, Models.Names.Length);
            }
            if (reader.BaseStream.Position != data.Length)
            {
                throw new InvalidDataException("花草库尾部数据异常");
            }
        }
    }

    internal sealed class SceneDetailHerbs : MonoBehaviour
    {
        private readonly List<(MeshRenderer Renderer, MeshFilter Filter, Mesh Original, Mesh Remaining)> _changes = new();
        private readonly List<MeshRenderer> _unbatched = new();
        private readonly List<MeshRenderer> _hidden = new();
        private readonly List<MeshRenderer> _casting = new();

        internal int Count
        {
            get; private set;
        }

        internal void Prepare(SceneDetailLayer owner, PolyModelRenderer model, ScnSceneInfo info, ScenePackRule rule, SceneDetailLayer.AddInstance add)
        {
            var visited = new HashSet<Texture>();
            var map = rule.table.Find(info);
            if (map == null)
            {
                return;
            }
            var kit = rule.herbs.Models;
            foreach (var pair in model.SourceTextures)
            {
                if (!map.TryGetValue(pair.Key, out string id) || pair.Value?.NativeObject is not Texture atlas || !visited.Add(atlas) ||
                    !owner.TryGetSources(model, atlas, out var group))
                {
                    continue;
                }
                var bed = rule.herbs.Beds[int.Parse(id, CultureInfo.InvariantCulture)];
                int start = _changes.Count;
                int shadows = _unbatched.Count;
                if (!TryReplace(owner, group, bed))
                {
                    _changes.RemoveRange(start, _changes.Count - start);
                    _unbatched.RemoveRange(shadows, _unbatched.Count - shadows);
                    Debug.LogWarning($"花草网格不匹配，保留原材质 {pair.Key}");
                    continue;
                }
                for (int i = start; i < _changes.Count; i++)
                {
                    owner.Reserve(_changes[i].Renderer);
                }
                foreach (var plant in bed.Plants)
                {
                    add(kit, kit.Names[plant.Variant], plant.Root, plant.Scale, plant.Angle * (360f / 256), plant.Tone / 200f, Mathf.Min(1.2f, plant.Scale * .67f));
                }
                Count += bed.Plants.Length;
            }
        }

        // The original material may also contain vines or props. Filter only
        // the selected UV region and discard the whole swap on a count mismatch.
        private bool TryReplace(SceneDetailLayer owner, List<MeshRenderer> group, HerbLibrary.Bed bed)
        {
            bool whole = bed.Region == new Rect(0, 0, 1, 1);
            int removed = 0;
            // Combined shadow meshes discard CPU data. For mixed atlases let
            // the retained geometry cast directly while the layer is active.
            bool split = !whole && group.Exists(r => r.shadowCastingMode == ShadowCastingMode.ShadowsOnly);
            foreach (var renderer in group)
            {
                if (owner.Replaced(renderer) || !renderer.TryGetComponent<MeshFilter>(out var filter))
                {
                    return false;
                }
                var mesh = filter.sharedMesh;
                if (mesh == null || mesh.subMeshCount != 1)
                {
                    return false;
                }
                bool shadow = renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
                Mesh remaining = null;
                if (whole || shadow)
                {
                    if (!shadow)
                    {
                        removed += (int)mesh.GetIndexCount(0) / 3;
                    }
                }
                else
                {
                    if (!mesh.isReadable)
                    {
                        return false;
                    }
                    var uv = mesh.uv;
                    if (uv.Length != mesh.vertexCount)
                    {
                        return false;
                    }
                    var indices = mesh.triangles;
                    int n = 0;
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                        if (bed.Region.Contains((uv[a] + uv[b] + uv[c]) / 3))
                        {
                            continue;
                        }
                        indices[n++] = a;
                        indices[n++] = b;
                        indices[n++] = c;
                    }
                    if (n > 0 && split && renderer.shadowCastingMode == ShadowCastingMode.Off)
                    {
                        _unbatched.Add(renderer);
                    }
                    if (n == indices.Length)
                    {
                        continue;
                    }
                    removed += (indices.Length - n) / 3;
                    if (n > 0)
                    {
                        remaining = owner.Own(Instantiate(mesh));
                        remaining.SetTriangles(indices, 0, n, 0, false);
                    }
                }
                _changes.Add((renderer, filter, mesh, remaining));
            }
            return removed == bed.Faces;
        }

        private void OnEnable()
        {
            foreach (var renderer in _unbatched)
            {
                if (renderer != null && renderer.shadowCastingMode == ShadowCastingMode.Off)
                {
                    _casting.Add(renderer);
                    renderer.shadowCastingMode = ShadowCastingMode.On;
                }
            }

            foreach (var item in _changes)
            {
                if (item.Renderer == null || item.Renderer.forceRenderingOff || item.Filter == null || item.Filter.sharedMesh != item.Original)
                {
                    continue;
                }
                if (item.Remaining != null)
                {
                    item.Filter.sharedMesh = item.Remaining;
                }
                else
                {
                    _hidden.Add(item.Renderer);
                    item.Renderer.forceRenderingOff = true;
                }
            }
        }

        private void OnDisable()
        {
            foreach (var renderer in _casting)
            {
                if (renderer != null && renderer.shadowCastingMode == ShadowCastingMode.On)
                {
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
            _casting.Clear();

            foreach (var renderer in _hidden)
            {
                if (renderer != null)
                {
                    renderer.forceRenderingOff = false;
                }
            }
            _hidden.Clear();

            foreach (var item in _changes)
            {
                if (item.Filter != null && item.Filter.sharedMesh == item.Remaining && item.Remaining != null)
                {
                    item.Filter.sharedMesh = item.Original;
                }
            }
        }
    }
}
